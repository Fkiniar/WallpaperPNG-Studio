using System.Text;
using K4os.Compression.LZ4;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace RePKGStudio.Core;

public static class TexDecoder
{
    private static readonly PngEncoder FastLosslessPngEncoder = new()
    {
        CompressionLevel = PngCompressionLevel.Level4
    };

    private static readonly JpegEncoder PreviewJpegEncoder = new()
    {
        Quality = 85
    };

    public static TexAssetInfo? InspectHeader(byte[] headerBytes, string entryPath, int totalBytes, int index)
    {
        if (headerBytes.Length < 56) return null;
        try
        {
            using var ms = new MemoryStream(headerBytes, writable: false);
            using var br = new BinaryReader(ms, Encoding.ASCII);

            string magic1 = ReadNullTerminatedAscii(br, 16);
            if (!magic1.StartsWith("TEXV", StringComparison.Ordinal)) return null;

            string magic2 = ReadNullTerminatedAscii(br, 16);
            if (!magic2.StartsWith("TEXI", StringComparison.Ordinal)) return null;

            int format = br.ReadInt32();
            int flags = br.ReadInt32();
            int texW = br.ReadInt32();
            int texH = br.ReadInt32();
            int imgW = br.ReadInt32();
            int imgH = br.ReadInt32();
            _ = br.ReadUInt32(); // unk0

            string container = ReadNullTerminatedAscii(br, 16);
            if (!container.StartsWith("TEXB", StringComparison.Ordinal)) return null;

            int imageCount = br.ReadInt32();
            int fif = -1;
            int isVideoMp4 = 0;

            if (container == "TEXB0003")
            {
                fif = br.ReadInt32();
            }
            else if (container == "TEXB0004" || string.CompareOrdinal(container, "TEXB0004") > 0)
            {
                fif = br.ReadInt32();
                if (ms.Position + 4 <= ms.Length)
                    isVideoMp4 = br.ReadInt32();
            }

            // Peek mipmap 0 header to detect uncompressed embedded MP4 ("ftyp") even when fif == -1 and isVideoMp4 == 0
            bool hasFtypMagic = false;
            int mipHdrSize = container == "TEXB0001" ? 16 : 24; // mipCount(4) + w(4) + h(4) + [lz4(4)+decomp(4)] + comp(4)
            if (imageCount > 0 && ms.Position + mipHdrSize + 12 <= ms.Length)
            {
                ms.Seek(mipHdrSize, SeekOrigin.Current);
                Span<byte> sig = stackalloc byte[12];
                if (ms.Read(sig) == 12 && sig[4] == (byte)'f' && sig[5] == (byte)'t' && sig[6] == (byte)'y' && sig[7] == (byte)'p')
                {
                    hasFtypMagic = true;
                }
            }

            bool isVideo = isVideoMp4 == 1 || fif == 35 || (flags & 32) != 0 || hasFtypMagic;
            int displayW = imgW > 0 ? imgW : texW;
            int displayH = imgH > 0 ? imgH : texH;

            string lowerPath = entryPath.ToLowerInvariant();
            string baseName = Path.GetFileNameWithoutExtension(lowerPath);

            bool isMask = format == 8 || format == 9
                || lowerPath.Contains("/masks/") || lowerPath.StartsWith("masks/")
                || lowerPath.Contains("/effects/") || lowerPath.StartsWith("effects/")
                || lowerPath.Contains("/particles/") || lowerPath.StartsWith("particles/")
                || lowerPath.Contains("/particle/") || lowerPath.StartsWith("particle/")
                || lowerPath.Contains("/presets/") || lowerPath.StartsWith("presets/")
                || baseName.EndsWith("_mask") || baseName.Contains("_mask_") || baseName.StartsWith("mask_")
                || baseName.EndsWith("_opacity") || baseName.Contains("opacity_mask")
                || baseName.EndsWith("_flow") || baseName.EndsWith("_normal") || baseName.Contains("ripplenormal")
                || baseName.EndsWith("_depth") || baseName.EndsWith("_noise")
                || baseName.Contains("motionblur") || baseName.Contains("lensflare")
                || baseName.Contains("赞助") || baseName.Contains("二维码") || baseName.Contains("qrcode");

            bool isFgFragment = !isMask && (
                lowerPath.Contains("/workshop/")
                || System.Text.RegularExpressions.Regex.IsMatch(baseName, @"(_fg|foreground|cutout)(_\d+|\d+)?$")
                || baseName.Contains("前景")
                || baseName is "clouds" or "cloud" or "fog" or "smoke" or "rain" or "snow");

            int longEdge = Math.Max(displayW, displayH);
            int shortEdge = Math.Min(displayW, displayH);
            bool isMain = !isMask && !isVideo && longEdge >= 960 && shortEdge >= 500;

            return new TexAssetInfo
            {
                Index = index,
                EntryPath = entryPath,
                DisplayName = Path.GetFileNameWithoutExtension(entryPath),
                ContainerVersion = container,
                TexFormat = format,
                FormatLabel = DescribeFormat(format, fif, isVideo),
                Flags = flags,
                TextureWidth = texW,
                TextureHeight = texH,
                ImageWidth = displayW,
                ImageHeight = displayH,
                FreeImageFormat = fif,
                IsVideoTexture = isVideo,
                IsMaskOrEffect = isMask,
                IsForegroundFragment = isFgFragment,
                IsRecommendedMain = isMain,
                CompressedBytes = totalBytes
            };
        }
        catch
        {
            return null;
        }
    }

    public static byte[] DecodeToPngBytes(byte[] texBytes)
    {
        var parsed = ExtractFirstMipmap(texBytes);
        if (parsed.IsVideoMp4)
            throw new InvalidOperationException("该 TEX 为内置 MP4 视频流贴图，无法直接作为静态贴图解码。");

        int cropW = parsed.ImageWidth > 0 ? parsed.ImageWidth : parsed.MipWidth;
        int cropH = parsed.ImageHeight > 0 ? parsed.ImageHeight : parsed.MipHeight;

        // Zero-recompression fast path when payload is already an unpadded PNG
        if (IsPngSignature(parsed.RawBytes) && TryReadPngDimensions(parsed.RawBytes, out int pngW, out int pngH))
        {
            if (cropW >= pngW && cropH >= pngH)
                return parsed.RawBytes;
        }

        using Image<Rgba32> img = BuildImageFromMipmap(parsed, cropW, cropH);
        using var outMs = new MemoryStream(Math.Max(65536, parsed.RawBytes.Length / 2));
        img.SaveAsPng(outMs, FastLosslessPngEncoder);
        return outMs.ToArray();
    }

    public static byte[] DecodeToThumbnailBytes(byte[] texBytes, int maxEdge, out string mimeType)
    {
        var parsed = ExtractFirstMipmap(texBytes);
        if (parsed.IsVideoMp4)
            throw new InvalidOperationException("Video TEX");

        int cropW = parsed.ImageWidth > 0 ? parsed.ImageWidth : parsed.MipWidth;
        int cropH = parsed.ImageHeight > 0 ? parsed.ImageHeight : parsed.MipHeight;

        using Image<Rgba32> img = BuildImageFromMipmap(parsed, cropW, cropH);
        int longest = Math.Max(img.Width, img.Height);
        if (longest > maxEdge && maxEdge > 0)
        {
            double ratio = (double)maxEdge / longest;
            int nw = Math.Max(1, (int)Math.Round(img.Width * ratio));
            int nh = Math.Max(1, (int)Math.Round(img.Height * ratio));
            img.Mutate(x => x.Resize(nw, nh));
        }

        // Use PNG for alpha/mask textures so transparency checkerboard shows nicely; JPEG for opaque large photos
        bool mayHaveAlpha = parsed.Format is 0 or 4 or 6 or 8 || parsed.FreeImageFormat == 13;
        using var outMs = new MemoryStream(32768);
        if (mayHaveAlpha)
        {
            mimeType = "image/png";
            img.SaveAsPng(outMs, FastLosslessPngEncoder);
        }
        else
        {
            mimeType = "image/jpeg";
            img.SaveAsJpeg(outMs, PreviewJpegEncoder);
        }
        return outMs.ToArray();
    }

    public static byte[]? TryExtractEmbeddedVideo(byte[] texBytes)
    {
        var parsed = ExtractFirstMipmap(texBytes);
        return parsed.IsVideoMp4 ? parsed.RawBytes : null;
    }

    private sealed class ParsedMipmap
    {
        public int Format;
        public int Flags;
        public int ImageWidth;
        public int ImageHeight;
        public int FreeImageFormat;
        public bool IsVideoMp4;
        public int MipWidth;
        public int MipHeight;
        public byte[] RawBytes = Array.Empty<byte>();
    }

    internal static (long Offset, long Length)? LocateVideo(string path, string entry)
    {
        using var fs = File.OpenRead(path);
        long end = fs.Length;
        if (!path.EndsWith(".tex", StringComparison.OrdinalIgnoreCase))
        {
            var target = PkgReader.ReadEntries(fs, out _).FirstOrDefault(e =>
                e.FullPath.Equals(entry, StringComparison.OrdinalIgnoreCase));
            if (target == null) return null;
            fs.Position = target.AbsoluteOffset;
            end = fs.Position + target.Length;
        }
        using var br = new BinaryReader(fs);
        var h = ReadMipHeader(br);
        long pos = fs.Position;
        if (h.Lz4 != 0 || pos + h.Size > end || h.Size < 12) return null;
        if (h.Video != 1 && h.Fif != 35 && !IsMp4Signature(br.ReadBytes(12))) return null;
        return (pos,h.Size);
    }

    private static (int Format,int Flags,int W,int H,int Fif,int Video,int MipW,int MipH,int Lz4,int Decoded,int Size) ReadMipHeader(BinaryReader br)
    {
        var ms = br.BaseStream;
        string magic1 = ReadNullTerminatedAscii(br, 16);
        if (!magic1.StartsWith("TEXV", StringComparison.Ordinal))
            throw new InvalidDataException($"未知的 TEX 头: {magic1}");

        string magic2 = ReadNullTerminatedAscii(br, 16);
        if (!magic2.StartsWith("TEXI", StringComparison.Ordinal))
            throw new InvalidDataException($"未知的 TEXI 头: {magic2}");

        int format = br.ReadInt32();
        int flags = br.ReadInt32();
        _ = br.ReadInt32(); // texW
        _ = br.ReadInt32(); // texH
        int imgW = br.ReadInt32();
        int imgH = br.ReadInt32();
        _ = br.ReadUInt32(); // unk0

        string container = ReadNullTerminatedAscii(br, 16);
        if (!container.StartsWith("TEXB", StringComparison.Ordinal))
            throw new InvalidDataException($"未知的 TEXB 容器版本: {container}");

        int imageCount = br.ReadInt32();
        if (imageCount <= 0)
            throw new InvalidDataException("TEX 文件不包含任何图像帧。");

        int fif = -1;
        int isVideoMp4 = 0;
        if (container == "TEXB0003")
        {
            fif = br.ReadInt32();
        }
        else if (container == "TEXB0004" || string.CompareOrdinal(container, "TEXB0004") > 0)
        {
            fif = br.ReadInt32();
            isVideoMp4 = br.ReadInt32();
        }

        int mipmapCount = br.ReadInt32();
        if (mipmapCount <= 0)
            throw new InvalidDataException("TEX 图像不包含任何 Mipmap。");

        int mipW = br.ReadInt32();
        int mipH = br.ReadInt32();
        int isLz4 = 0;
        int decompressedSize = 0;
        int compressedSize;

        if (container == "TEXB0001")
        {
            compressedSize = br.ReadInt32();
        }
        else
        {
            isLz4 = br.ReadInt32();
            decompressedSize = br.ReadInt32();
            compressedSize = br.ReadInt32();
        }

        if (compressedSize <= 0 || ms.Position + compressedSize > ms.Length)
            throw new InvalidDataException($"TEX 数据块长度异常: {compressedSize}");

        return (format,flags,imgW,imgH,fif,isVideoMp4,mipW,mipH,isLz4,decompressedSize,compressedSize);
    }

    private static ParsedMipmap ExtractFirstMipmap(byte[] texBytes)
    {
        using var ms = new MemoryStream(texBytes, writable: false);
        using var br = new BinaryReader(ms, Encoding.ASCII);

        var (format, flags, imgW, imgH, fif, isVideoMp4, mipW, mipH, isLz4, decompressedSize, compressedSize) = ReadMipHeader(br);
        byte[] payload = br.ReadBytes(compressedSize);
        byte[] rawBytes;

        if (isLz4 == 1)
        {
            if (decompressedSize <= 0 || decompressedSize > 512 * 1024 * 1024)
                throw new InvalidDataException($"异常的 LZ4 解压目标大小: {decompressedSize}");
            rawBytes = new byte[decompressedSize];
            int written = LZ4Codec.Decode(payload, 0, payload.Length, rawBytes, 0, decompressedSize);
            if (written < 0)
                throw new InvalidDataException("TEX LZ4 数据块解压失败。");
        }
        else
        {
            rawBytes = payload;
        }

        bool isMp4 = isVideoMp4 == 1 || fif == 35 || IsMp4Signature(rawBytes);

        return new ParsedMipmap
        {
            Format = format,
            Flags = flags,
            ImageWidth = imgW,
            ImageHeight = imgH,
            FreeImageFormat = fif,
            IsVideoMp4 = isMp4,
            MipWidth = mipW,
            MipHeight = mipH,
            RawBytes = rawBytes
        };
    }

    private static Image<Rgba32> BuildImageFromMipmap(ParsedMipmap parsed, int cropW, int cropH)
    {
        bool isEncodedImage = parsed.FreeImageFormat != -1
            || IsPngSignature(parsed.RawBytes)
            || IsJpegSignature(parsed.RawBytes)
            || IsGifOrBmpOrWebpSignature(parsed.RawBytes);

        if (isEncodedImage)
        {
            Image<Rgba32> loaded = Image.Load<Rgba32>(parsed.RawBytes);
            int targetW = Math.Min(cropW > 0 ? cropW : loaded.Width, loaded.Width);
            int targetH = Math.Min(cropH > 0 ? cropH : loaded.Height, loaded.Height);
            if ((parsed.Flags & 4) == 0 && targetW > 0 && targetH > 0 && (targetW < loaded.Width || targetH < loaded.Height))
            {
                loaded.Mutate(x => x.Crop(new Rectangle(0, 0, targetW, targetH)));
            }
            return loaded;
        }

        int srcW = parsed.MipWidth;
        int srcH = parsed.MipHeight;
        int outW = (parsed.Flags & 4) == 0 && cropW > 0 ? Math.Min(cropW, srcW) : srcW;
        int outH = (parsed.Flags & 4) == 0 && cropH > 0 ? Math.Min(cropH, srcH) : srcH;

        return parsed.Format switch
        {
            0 => DecodeRgba8888(parsed.RawBytes, srcW, srcH, outW, outH),
            4 => DecodeDxt5(parsed.RawBytes, srcW, srcH, outW, outH),
            6 => DecodeDxt3(parsed.RawBytes, srcW, srcH, outW, outH),
            7 => DecodeDxt1(parsed.RawBytes, srcW, srcH, outW, outH),
            8 => DecodeRg88(parsed.RawBytes, srcW, srcH, outW, outH),
            9 => DecodeR8(parsed.RawBytes, srcW, srcH, outW, outH),
            _ => throw new NotSupportedException($"暂不支持的 TEX 像素格式编号: {parsed.Format}")
        };
    }

    private static Image<Rgba32> DecodeRgba8888(byte[] raw, int srcW, int srcH, int outW, int outH)
    {
        var img = new Image<Rgba32>(outW, outH);
        int srcStride = srcW * 4;
        img.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < outH; y++)
            {
                int rowOff = y * srcStride;
                if (rowOff + outW * 4 > raw.Length) break;
                Span<Rgba32> dstRow = accessor.GetRowSpan(y);
                int p = rowOff;
                for (int x = 0; x < outW; x++)
                {
                    dstRow[x] = new Rgba32(raw[p], raw[p + 1], raw[p + 2], raw[p + 3]);
                    p += 4;
                }
            }
        });
        return img;
    }

    private static Image<Rgba32> DecodeRg88(byte[] raw, int srcW, int srcH, int outW, int outH)
    {
        var img = new Image<Rgba32>(outW, outH);
        int srcStride = srcW * 2;
        img.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < outH; y++)
            {
                int rowOff = y * srcStride;
                if (rowOff + outW * 2 > raw.Length) break;
                Span<Rgba32> dstRow = accessor.GetRowSpan(y);
                int p = rowOff;
                for (int x = 0; x < outW; x++)
                {
                    byte lum = raw[p];
                    byte alpha = raw[p + 1];
                    dstRow[x] = new Rgba32(lum, lum, lum, alpha);
                    p += 2;
                }
            }
        });
        return img;
    }

    private static Image<Rgba32> DecodeR8(byte[] raw, int srcW, int srcH, int outW, int outH)
    {
        var img = new Image<Rgba32>(outW, outH);
        img.ProcessPixelRows(accessor =>
        {
            for (int y = 0; y < outH; y++)
            {
                int rowOff = y * srcW;
                if (rowOff + outW > raw.Length) break;
                Span<Rgba32> dstRow = accessor.GetRowSpan(y);
                for (int x = 0; x < outW; x++)
                {
                    byte v = raw[rowOff + x];
                    dstRow[x] = new Rgba32(v, v, v, 255);
                }
            }
        });
        return img;
    }

    private static Image<Rgba32> DecodeDxt1(byte[] raw, int srcW, int srcH, int outW, int outH)
    {
        int blocksX = Math.Max(1, (srcW + 3) / 4);
        int outBlocksY = Math.Max(1, (outH + 3) / 4);
        int outBlocksX = Math.Min(blocksX, (outW + 3) / 4);

        var pixels = new Rgba32[outW * outH];

        Parallel.For(0, outBlocksY, by =>
        {
            Span<Rgba32> palette = stackalloc Rgba32[4];
            int rowBlockBase = by * blocksX * 8;

            for (int bx = 0; bx < outBlocksX; bx++)
            {
                int pos = rowBlockBase + bx * 8;
                if (pos + 8 > raw.Length) break;

                ushort c0 = (ushort)(raw[pos] | (raw[pos + 1] << 8));
                ushort c1 = (ushort)(raw[pos + 2] | (raw[pos + 3] << 8));
                uint idxBits = (uint)(raw[pos + 4] | (raw[pos + 5] << 8) | (raw[pos + 6] << 16) | (raw[pos + 7] << 24));

                UnpackRgb565(c0, out byte r0, out byte g0, out byte b0);
                UnpackRgb565(c1, out byte r1, out byte g1, out byte b1);

                palette[0] = new Rgba32(r0, g0, b0, 255);
                palette[1] = new Rgba32(r1, g1, b1, 255);
                if (c0 > c1)
                {
                    palette[2] = new Rgba32((byte)((2 * r0 + r1) / 3), (byte)((2 * g0 + g1) / 3), (byte)((2 * b0 + b1) / 3), 255);
                    palette[3] = new Rgba32((byte)((r0 + 2 * r1) / 3), (byte)((g0 + 2 * g1) / 3), (byte)((b0 + 2 * b1) / 3), 255);
                }
                else
                {
                    palette[2] = new Rgba32((byte)((r0 + r1) / 2), (byte)((g0 + g1) / 2), (byte)((b0 + b1) / 2), 255);
                    palette[3] = new Rgba32(0, 0, 0, 0);
                }

                int baseX = bx * 4;
                int baseY = by * 4;
                for (int py = 0; py < 4; py++)
                {
                    int y = baseY + py;
                    if (y >= outH) break;
                    int dstRow = y * outW;
                    for (int px = 0; px < 4; px++)
                    {
                        int x = baseX + px;
                        if (x < outW)
                        {
                            int ci = (int)((idxBits >> (2 * (py * 4 + px))) & 0x3);
                            pixels[dstRow + x] = palette[ci];
                        }
                    }
                }
            }
        });

        return Image.LoadPixelData<Rgba32>(pixels, outW, outH);
    }

    private static Image<Rgba32> DecodeDxt3(byte[] raw, int srcW, int srcH, int outW, int outH)
    {
        int blocksX = Math.Max(1, (srcW + 3) / 4);
        int outBlocksY = Math.Max(1, (outH + 3) / 4);
        int outBlocksX = Math.Min(blocksX, (outW + 3) / 4);

        var pixels = new Rgba32[outW * outH];

        Parallel.For(0, outBlocksY, by =>
        {
            Span<Rgba32> palette = stackalloc Rgba32[4];
            int rowBlockBase = by * blocksX * 16;

            for (int bx = 0; bx < outBlocksX; bx++)
            {
                int pos = rowBlockBase + bx * 16;
                if (pos + 16 > raw.Length) break;

                ulong alphaBits = BitConverter.ToUInt64(raw, pos);
                ushort c0 = (ushort)(raw[pos + 8] | (raw[pos + 9] << 8));
                ushort c1 = (ushort)(raw[pos + 10] | (raw[pos + 11] << 8));
                uint idxBits = BitConverter.ToUInt32(raw, pos + 12);

                UnpackRgb565(c0, out byte r0, out byte g0, out byte b0);
                UnpackRgb565(c1, out byte r1, out byte g1, out byte b1);

                palette[0] = new Rgba32(r0, g0, b0, 255);
                palette[1] = new Rgba32(r1, g1, b1, 255);
                palette[2] = new Rgba32((byte)((2 * r0 + r1) / 3), (byte)((2 * g0 + g1) / 3), (byte)((2 * b0 + b1) / 3), 255);
                palette[3] = new Rgba32((byte)((r0 + 2 * r1) / 3), (byte)((g0 + 2 * g1) / 3), (byte)((b0 + 2 * b1) / 3), 255);

                int baseX = bx * 4;
                int baseY = by * 4;
                for (int py = 0; py < 4; py++)
                {
                    int y = baseY + py;
                    if (y >= outH) break;
                    int dstRow = y * outW;
                    for (int px = 0; px < 4; px++)
                    {
                        int x = baseX + px;
                        if (x < outW)
                        {
                            int pi = py * 4 + px;
                            int ci = (int)((idxBits >> (2 * pi)) & 0x3);
                            byte a = (byte)(((alphaBits >> (4 * pi)) & 0xFUL) * 17UL);
                            Rgba32 col = palette[ci];
                            col.A = a;
                            pixels[dstRow + x] = col;
                        }
                    }
                }
            }
        });

        return Image.LoadPixelData<Rgba32>(pixels, outW, outH);
    }

    private static Image<Rgba32> DecodeDxt5(byte[] raw, int srcW, int srcH, int outW, int outH)
    {
        int blocksX = Math.Max(1, (srcW + 3) / 4);
        int outBlocksY = Math.Max(1, (outH + 3) / 4);
        int outBlocksX = Math.Min(blocksX, (outW + 3) / 4);

        var pixels = new Rgba32[outW * outH];

        Parallel.For(0, outBlocksY, by =>
        {
            Span<Rgba32> palette = stackalloc Rgba32[4];
            Span<byte> alphas = stackalloc byte[8];
            int rowBlockBase = by * blocksX * 16;

            for (int bx = 0; bx < outBlocksX; bx++)
            {
                int pos = rowBlockBase + bx * 16;
                if (pos + 16 > raw.Length) break;

                byte a0 = raw[pos];
                byte a1 = raw[pos + 1];
                alphas[0] = a0;
                alphas[1] = a1;
                if (a0 > a1)
                {
                    alphas[2] = (byte)((6 * a0 + 1 * a1) / 7);
                    alphas[3] = (byte)((5 * a0 + 2 * a1) / 7);
                    alphas[4] = (byte)((4 * a0 + 3 * a1) / 7);
                    alphas[5] = (byte)((3 * a0 + 4 * a1) / 7);
                    alphas[6] = (byte)((2 * a0 + 5 * a1) / 7);
                    alphas[7] = (byte)((1 * a0 + 6 * a1) / 7);
                }
                else
                {
                    alphas[2] = (byte)((4 * a0 + 1 * a1) / 5);
                    alphas[3] = (byte)((3 * a0 + 2 * a1) / 5);
                    alphas[4] = (byte)((2 * a0 + 3 * a1) / 5);
                    alphas[5] = (byte)((1 * a0 + 4 * a1) / 5);
                    alphas[6] = 0;
                    alphas[7] = 255;
                }

                ulong alphaCode = (ulong)raw[pos + 2]
                    | ((ulong)raw[pos + 3] << 8)
                    | ((ulong)raw[pos + 4] << 16)
                    | ((ulong)raw[pos + 5] << 24)
                    | ((ulong)raw[pos + 6] << 32)
                    | ((ulong)raw[pos + 7] << 40);

                ushort c0 = (ushort)(raw[pos + 8] | (raw[pos + 9] << 8));
                ushort c1 = (ushort)(raw[pos + 10] | (raw[pos + 11] << 8));
                uint idxBits = BitConverter.ToUInt32(raw, pos + 12);

                UnpackRgb565(c0, out byte r0, out byte g0, out byte b0);
                UnpackRgb565(c1, out byte r1, out byte g1, out byte b1);

                palette[0] = new Rgba32(r0, g0, b0, 255);
                palette[1] = new Rgba32(r1, g1, b1, 255);
                palette[2] = new Rgba32((byte)((2 * r0 + r1) / 3), (byte)((2 * g0 + g1) / 3), (byte)((2 * b0 + b1) / 3), 255);
                palette[3] = new Rgba32((byte)((r0 + 2 * r1) / 3), (byte)((g0 + 2 * g1) / 3), (byte)((b0 + 2 * b1) / 3), 255);

                int baseX = bx * 4;
                int baseY = by * 4;
                for (int py = 0; py < 4; py++)
                {
                    int y = baseY + py;
                    if (y >= outH) break;
                    int dstRow = y * outW;
                    for (int px = 0; px < 4; px++)
                    {
                        int x = baseX + px;
                        if (x < outW)
                        {
                            int pi = py * 4 + px;
                            int ci = (int)((idxBits >> (2 * pi)) & 0x3);
                            int ai = (int)((alphaCode >> (3 * pi)) & 0x7UL);
                            Rgba32 col = palette[ci];
                            col.A = alphas[ai];
                            pixels[dstRow + x] = col;
                        }
                    }
                }
            }
        });

        return Image.LoadPixelData<Rgba32>(pixels, outW, outH);
    }

    private static void UnpackRgb565(ushort c, out byte r, out byte g, out byte b)
    {
        int r5 = (c >> 11) & 0x1F;
        int g6 = (c >> 5) & 0x3F;
        int b5 = c & 0x1F;
        r = (byte)((r5 << 3) | (r5 >> 2));
        g = (byte)((g6 << 2) | (g6 >> 4));
        b = (byte)((b5 << 3) | (b5 >> 2));
    }

    private static string ReadNullTerminatedAscii(BinaryReader br, int maxLen)
    {
        Span<byte> buf = stackalloc byte[maxLen];
        int n = 0;
        while (n < maxLen && br.BaseStream.Position < br.BaseStream.Length)
        {
            byte b = br.ReadByte();
            if (b == 0) break;
            buf[n++] = b;
        }
        return Encoding.ASCII.GetString(buf.Slice(0, n));
    }

    private static bool IsPngSignature(byte[] data) =>
        data.Length >= 8 && data[0] == 0x89 && data[1] == 0x50 && data[2] == 0x4E && data[3] == 0x47;

    private static bool IsJpegSignature(byte[] data) =>
        data.Length >= 3 && data[0] == 0xFF && data[1] == 0xD8 && data[2] == 0xFF;

    private static bool IsGifOrBmpOrWebpSignature(byte[] data) =>
        (data.Length >= 4 && data[0] == 'G' && data[1] == 'I' && data[2] == 'F')
        || (data.Length >= 2 && data[0] == 'B' && data[1] == 'M')
        || (data.Length >= 12 && data[0] == 'R' && data[1] == 'I' && data[2] == 'F' && data[3] == 'F' && data[8] == 'W' && data[9] == 'E' && data[10] == 'B' && data[11] == 'P');

    private static bool IsMp4Signature(byte[] data) =>
        data.Length >= 12 && data[4] == 'f' && data[5] == 't' && data[6] == 'y' && data[7] == 'p';

    private static bool TryReadPngDimensions(byte[] png, out int width, out int height)
    {
        width = 0;
        height = 0;
        if (png.Length < 24) return false;
        width = (png[16] << 24) | (png[17] << 16) | (png[18] << 8) | png[19];
        height = (png[20] << 24) | (png[21] << 16) | (png[22] << 8) | png[23];
        return width > 0 && height > 0;
    }

    private static string DescribeFormat(int fmt, int fif, bool isVideo)
    {
        if (isVideo) return "MP4 视频流";
        if (fif == 13) return "原图 PNG";
        if (fif == 2) return "原图 JPG";
        if (fif == 25) return "GIF 动图";
        return fmt switch
        {
            0 => "RGBA 无损",
            4 => "DXT5 高清",
            6 => "DXT3 透明",
            7 => "DXT1 压缩",
            8 => "RG88 遮罩",
            9 => "R8 灰度遮罩",
            _ => $"TEX-{fmt}"
        };
    }
}
