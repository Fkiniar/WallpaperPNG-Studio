using System.Globalization;
using System.Numerics;
using System.Text;
using System.Text.Json;
using SixLabors.ImageSharp;
using SixLabors.ImageSharp.Formats.Jpeg;
using SixLabors.ImageSharp.Formats.Png;
using SixLabors.ImageSharp.PixelFormats;
using SixLabors.ImageSharp.Processing;

namespace RePKGStudio.Core;

public static class SceneCompositor
{
    public const string CompositeEntryKey = "__SCENE_COMPOSITE__";

    private static readonly PngEncoder LosslessPng = new() { CompressionLevel = PngCompressionLevel.Level4 };
    private static readonly JpegEncoder ThumbJpeg = new() { Quality = 88 };

    private sealed class SceneLayerSpec
    {
        public int Id;
        public int? ParentId;
        public string Name = "";
        public bool SelfVisible = true;
        public string? ImageModelPath;
        public string? AttachmentName;
        public Vector2 Origin;
        public bool HasOrigin;
        public Vector2 Size;
        public bool HasSize;
        public Vector3 Scale = Vector3.One;
        public float AngleZRad;
        public float Alpha = 1f;
        public Vector3 ColorTint = Vector3.One;
        public string? ResolvedTexEntryPath;
        public string? PuppetMdlPath;
        public int? PrimaryAnimId;
        public bool HasActiveNonAdditiveAnim;
        public string Blending = "normal";
        public bool IsExcludedWidgetOrUtil;
    }

    private sealed class PuppetModelData
    {
        public Dictionary<string, Vector2> Attachments { get; } = new(StringComparer.OrdinalIgnoreCase);
        public bool HasValidMeshAndPose;
        public VertexData[] Vertices = Array.Empty<VertexData>();
        public ushort[] Indices = Array.Empty<ushort>();
        public float[][] SkinMatrices = Array.Empty<float[]>();
    }

    private struct VertexData
    {
        public float X, Y;
        public int B0, B1, B2, B3;
        public float W0, W1, W2, W3;
        public float U, V;
    }

    public sealed class ScenePlan
    {
        public int CanvasWidth { get; set; }
        public int CanvasHeight { get; set; }
        public int DrawableLayerCount { get; set; }
    }

    public static ScenePlan? TryInspectScene(FileStream fs, List<PkgEntry> entries)
    {
        var map = BuildEntryMap(entries);
        var plan = BuildPlanInternal(fs, map, out var drawOrder);
        if (plan == null || drawOrder.VisibleLayers.Count < 2)
            return null;
        return plan;
    }

    public static byte[] RenderCompositePng(FileStream fs, List<PkgEntry> entries, int maxEdge, out string mimeType)
    {
        var map = BuildEntryMap(entries);
        var plan = BuildPlanInternal(fs, map, out var drawOrder)
            ?? throw new InvalidOperationException("该壁纸包不包含可合成的多图层 2D 场景。");

        int canvasW = Math.Clamp(plan.CanvasWidth, 64, 7680);
        int canvasH = Math.Clamp(plan.CanvasHeight, 64, 4320);

        float renderScale = 1f;
        if (maxEdge > 0 && Math.Max(canvasW, canvasH) > maxEdge)
        {
            renderScale = (float)maxEdge / Math.Max(canvasW, canvasH);
        }

        int outW = Math.Max(1, (int)Math.Round(canvasW * renderScale));
        int outH = Math.Max(1, (int)Math.Round(canvasH * renderScale));

        using var canvas = new Image<Rgba32>(outW, outH, new Rgba32(10, 12, 16, 255));

        var objById = drawOrder.AllObjectsById;
        var puppetCache = new Dictionary<string, PuppetModelData>(StringComparer.OrdinalIgnoreCase);
        var decodedTexCache = new Dictionary<string, byte[]>(StringComparer.OrdinalIgnoreCase);

        foreach (var layer in drawOrder.VisibleLayers)
        {
            if (string.IsNullOrEmpty(layer.ResolvedTexEntryPath) || !map.TryGetValue(layer.ResolvedTexEntryPath, out var texEntry))
                continue;

            try
            {
                byte[] prefix = PkgReader.ReadEntryPrefix(fs, texEntry, 128);
                var hdr = TexDecoder.InspectHeader(prefix, texEntry.FullPath, texEntry.Length, 0);
                if (hdr == null || hdr.IsVideoTexture || hdr.TexFormat == 9)
                    continue;

                if (!decodedTexCache.TryGetValue(layer.ResolvedTexEntryPath, out byte[]? pngBytes))
                {
                    byte[] rawTex = PkgReader.ReadEntryBytes(fs, texEntry);
                    pngBytes = TexDecoder.DecodeToPngBytes(rawTex);
                    decodedTexCache[layer.ResolvedTexEntryPath] = pngBytes;
                }

                using Image<Rgba32> sprite = Image.Load<Rgba32>(pngBytes);

                ComputeWorldTransform(
                    layer,
                    canvasW,
                    canvasH,
                    objById,
                    fs,
                    map,
                    puppetCache,
                    out Vector2 worldOrigin,
                    out Vector2 worldScale,
                    out float worldAngleRad);

                float opacity = Math.Clamp(layer.Alpha, 0f, 1f);
                if (opacity <= 0.01f) continue;

                // Check if this layer is an animated 2D Puppet Mesh (e.g. Live2D-style assembled character parts)
                if (!string.IsNullOrEmpty(layer.PuppetMdlPath) && layer.HasActiveNonAdditiveAnim)
                {
                    var pData = GetOrLoadPuppet(layer.PuppetMdlPath, layer.PrimaryAnimId, fs, map, puppetCache);
                    if (pData.HasValidMeshAndPose && pData.Vertices.Length > 0 && pData.Indices.Length >= 3)
                    {
                        RasterizeSkinnedPuppet(
                            canvas,
                            sprite,
                            pData,
                            worldOrigin,
                            worldScale,
                            worldAngleRad,
                            canvasH,
                            renderScale,
                            opacity,
                            layer.ColorTint,
                            layer.Blending);
                        continue;
                    }
                }

                float baseW = layer.HasSize && layer.Size.X > 1 ? layer.Size.X : sprite.Width;
                float baseH = layer.HasSize && layer.Size.Y > 1 ? layer.Size.Y : sprite.Height;

                float targetW = baseW * Math.Abs(worldScale.X) * renderScale;
                float targetH = baseH * Math.Abs(worldScale.Y) * renderScale;
                if (targetW < 1.5f || targetH < 1.5f || targetW > outW * 4 || targetH > outH * 4)
                    continue;

                int rw = Math.Max(1, (int)Math.Round(targetW));
                int rh = Math.Max(1, (int)Math.Round(targetH));

                sprite.Mutate(ctx =>
                {
                    if (worldScale.X < 0) ctx.Flip(FlipMode.Horizontal);
                    if (worldScale.Y < 0) ctx.Flip(FlipMode.Vertical);
                    if (sprite.Width != rw || sprite.Height != rh)
                        ctx.Resize(rw, rh);

                    if (Math.Abs(worldAngleRad) > 0.003f)
                    {
                        float deg = -worldAngleRad * (180f / MathF.PI);
                        ctx.Rotate(deg);
                    }
                });

                if (Math.Abs(layer.ColorTint.X - 1f) > 0.02f ||
                    Math.Abs(layer.ColorTint.Y - 1f) > 0.02f ||
                    Math.Abs(layer.ColorTint.Z - 1f) > 0.02f)
                {
                    ApplyColorTint(sprite, layer.ColorTint);
                }

                float screenCx = worldOrigin.X * renderScale;
                float screenCy = (canvasH - worldOrigin.Y) * renderScale;
                int drawX = (int)Math.Round(screenCx - sprite.Width * 0.5f);
                int drawY = (int)Math.Round(screenCy - sprite.Height * 0.5f);

                if (drawX >= outW || drawY >= outH || drawX + sprite.Width <= 0 || drawY + sprite.Height <= 0)
                    continue;

                PixelColorBlendingMode blendMode = layer.Blending switch
                {
                    "additive" => PixelColorBlendingMode.Add,
                    "screen" => PixelColorBlendingMode.Screen,
                    "multiply" => PixelColorBlendingMode.Multiply,
                    _ => PixelColorBlendingMode.Normal
                };

                canvas.Mutate(ctx => ctx.DrawImage(sprite, new Point(drawX, drawY), blendMode, PixelAlphaCompositionMode.SrcOver, opacity));
            }
            catch
            {
                // Skip single faulty layer gracefully
            }
        }

        using var outMs = new MemoryStream(outW * outH);
        if (maxEdge > 0 && maxEdge <= 600)
        {
            mimeType = "image/jpeg";
            canvas.SaveAsJpeg(outMs, ThumbJpeg);
        }
        else
        {
            mimeType = "image/png";
            canvas.SaveAsPng(outMs, LosslessPng);
        }
        return outMs.ToArray();
    }

    private static void RasterizeSkinnedPuppet(
        Image<Rgba32> canvas,
        Image<Rgba32> sprite,
        PuppetModelData puppet,
        Vector2 worldOrigin,
        Vector2 worldScale,
        float worldAngleRad,
        int canvasH,
        float renderScale,
        float layerOpacity,
        Vector3 tint,
        string blending)
    {
        int vCount = puppet.Vertices.Length;
        var screenPts = new Vector2[vCount];
        float cos = MathF.Cos(worldAngleRad);
        float sin = MathF.Sin(worldAngleRad);
        var skins = puppet.SkinMatrices;
        int skinCount = skins.Length;

        for (int i = 0; i < vCount; i++)
        {
            ref readonly var v = ref puppet.Vertices[i];
            float sx = 0f, sy = 0f, wSum = 0f;

            AccumulateBone(v.X, v.Y, v.B0, v.W0, skins, skinCount, ref sx, ref sy, ref wSum);
            AccumulateBone(v.X, v.Y, v.B1, v.W1, skins, skinCount, ref sx, ref sy, ref wSum);
            AccumulateBone(v.X, v.Y, v.B2, v.W2, skins, skinCount, ref sx, ref sy, ref wSum);
            AccumulateBone(v.X, v.Y, v.B3, v.W3, skins, skinCount, ref sx, ref sy, ref wSum);

            if (wSum < 0.001f)
            {
                sx = v.X;
                sy = v.Y;
            }
            else if (Math.Abs(wSum - 1f) > 0.01f)
            {
                sx /= wSum;
                sy /= wSum;
            }

            float lx = sx * worldScale.X;
            float ly = sy * worldScale.Y;
            float wx = worldOrigin.X + (lx * cos - ly * sin);
            float wy = worldOrigin.Y + (lx * sin + ly * cos);

            screenPts[i] = new Vector2(wx * renderScale, (canvasH - wy) * renderScale);
        }

        // Copy sprite pixels into flat array for fast bilinear sampling
        int texW = sprite.Width;
        int texH = sprite.Height;
        var texPixels = new Rgba32[texW * texH];
        sprite.CopyPixelDataTo(texPixels);

        int dstW = canvas.Width;
        int dstH = canvas.Height;
        var dstPixels = new Rgba32[dstW * dstH];
        canvas.CopyPixelDataTo(dstPixels);

        bool isAdd = blending == "additive";
        float rTint = Math.Clamp(tint.X, 0f, 2f);
        float gTint = Math.Clamp(tint.Y, 0f, 2f);
        float bTint = Math.Clamp(tint.Z, 0f, 2f);

        ushort[] idx = puppet.Indices;
        for (int t = 0; t + 2 < idx.Length; t += 3)
        {
            int i0 = idx[t], i1 = idx[t + 1], i2 = idx[t + 2];
            if (i0 >= vCount || i1 >= vCount || i2 >= vCount) continue;

            Vector2 p0 = screenPts[i0], p1 = screenPts[i1], p2 = screenPts[i2];
            float denom = (p1.Y - p2.Y) * (p0.X - p2.X) + (p2.X - p1.X) * (p0.Y - p2.Y);
            if (Math.Abs(denom) < 0.0001f) continue;
            float invDenom = 1f / denom;

            int minX = Math.Max(0, (int)MathF.Floor(MathF.Min(p0.X, MathF.Min(p1.X, p2.X))));
            int maxX = Math.Min(dstW - 1, (int)MathF.Ceiling(MathF.Max(p0.X, MathF.Max(p1.X, p2.X))));
            int minY = Math.Max(0, (int)MathF.Floor(MathF.Min(p0.Y, MathF.Min(p1.Y, p2.Y))));
            int maxY = Math.Min(dstH - 1, (int)MathF.Ceiling(MathF.Max(p0.Y, MathF.Max(p1.Y, p2.Y))));
            if (minX > maxX || minY > maxY) continue;

            float u0 = puppet.Vertices[i0].U, v0 = puppet.Vertices[i0].V;
            float u1 = puppet.Vertices[i1].U, v1 = puppet.Vertices[i1].V;
            float u2 = puppet.Vertices[i2].U, v2 = puppet.Vertices[i2].V;

            for (int y = minY; y <= maxY; y++)
            {
                float py = y + 0.5f;
                int rowOff = y * dstW;
                for (int x = minX; x <= maxX; x++)
                {
                    float px = x + 0.5f;
                    float w0 = ((p1.Y - p2.Y) * (px - p2.X) + (p2.X - p1.X) * (py - p2.Y)) * invDenom;
                    float w1 = ((p2.Y - p0.Y) * (px - p2.X) + (p0.X - p2.X) * (py - p2.Y)) * invDenom;
                    float w2 = 1f - w0 - w1;
                    if (w0 < -0.0005f || w1 < -0.0005f || w2 < -0.0005f) continue;

                    float u = Math.Clamp(w0 * u0 + w1 * u1 + w2 * u2, 0f, 1f);
                    float v = Math.Clamp(w0 * v0 + w1 * v1 + w2 * v2, 0f, 1f);

                    Rgba32 src = SampleBilinear(texPixels, texW, texH, u * (texW - 1), v * (texH - 1));
                    float srcA = (src.A / 255f) * layerOpacity;
                    if (srcA <= 0.003f) continue;

                    float sr = Math.Clamp(src.R * rTint, 0f, 255f);
                    float sg = Math.Clamp(src.G * gTint, 0f, 255f);
                    float sb = Math.Clamp(src.B * bTint, 0f, 255f);

                    ref Rgba32 dst = ref dstPixels[rowOff + x];
                    if (isAdd)
                    {
                        dst.R = (byte)Math.Min(255, (int)(dst.R + sr * srcA));
                        dst.G = (byte)Math.Min(255, (int)(dst.G + sg * srcA));
                        dst.B = (byte)Math.Min(255, (int)(dst.B + sb * srcA));
                    }
                    else
                    {
                        float invA = 1f - srcA;
                        dst.R = (byte)Math.Clamp((int)(sr * srcA + dst.R * invA), 0, 255);
                        dst.G = (byte)Math.Clamp((int)(sg * srcA + dst.G * invA), 0, 255);
                        dst.B = (byte)Math.Clamp((int)(sb * srcA + dst.B * invA), 0, 255);
                        dst.A = 255;
                    }
                }
            }
        }

        // Write updated pixels back to canvas
        canvas.ProcessPixelRows(acc =>
        {
            for (int y = 0; y < dstH; y++)
            {
                dstPixels.AsSpan(y * dstW, dstW).CopyTo(acc.GetRowSpan(y));
            }
        });
    }

    private static void AccumulateBone(float vx, float vy, int boneIdx, float weight, float[][] skins, int skinCount, ref float sx, ref float sy, ref float wSum)
    {
        if (weight <= 0.0001f || boneIdx < 0 || boneIdx >= skinCount) return;
        float[] m = skins[boneIdx];
        sx += weight * (m[0] * vx + m[4] * vy + m[12]);
        sy += weight * (m[1] * vx + m[5] * vy + m[13]);
        wSum += weight;
    }

    private static Rgba32 SampleBilinear(Rgba32[] tex, int w, int h, float fx, float fy)
    {
        int x0 = Math.Clamp((int)fx, 0, w - 1);
        int y0 = Math.Clamp((int)fy, 0, h - 1);
        int x1 = Math.Min(x0 + 1, w - 1);
        int y1 = Math.Min(y0 + 1, h - 1);
        float tx = fx - x0;
        float ty = fy - y0;

        Rgba32 c00 = tex[y0 * w + x0];
        Rgba32 c10 = tex[y0 * w + x1];
        Rgba32 c01 = tex[y1 * w + x0];
        Rgba32 c11 = tex[y1 * w + x1];

        float w00 = (1f - tx) * (1f - ty);
        float w10 = tx * (1f - ty);
        float w01 = (1f - tx) * ty;
        float w11 = tx * ty;

        return new Rgba32(
            (byte)(c00.R * w00 + c10.R * w10 + c01.R * w01 + c11.R * w11),
            (byte)(c00.G * w00 + c10.G * w10 + c01.G * w01 + c11.G * w11),
            (byte)(c00.B * w00 + c10.B * w10 + c01.B * w01 + c11.B * w11),
            (byte)(c00.A * w00 + c10.A * w10 + c01.A * w01 + c11.A * w11));
    }

    private sealed class DrawOrderBundle
    {
        public Dictionary<int, SceneLayerSpec> AllObjectsById { get; } = new();
        public List<SceneLayerSpec> VisibleLayers { get; } = new();
    }

    private static ScenePlan? BuildPlanInternal(
        FileStream fs,
        Dictionary<string, PkgEntry> map,
        out DrawOrderBundle bundle)
    {
        bundle = new DrawOrderBundle();
        if (!map.TryGetValue("scene.json", out var sceneEntry))
            return null;

        using var sceneDoc = ReadJsonEntry(fs, sceneEntry);
        if (sceneDoc == null) return null;
        var root = sceneDoc.RootElement;

        int orthoW = 1920, orthoH = 1080;
        if (root.TryGetProperty("general", out var gen) && gen.ValueKind == JsonValueKind.Object)
        {
            if (gen.TryGetProperty("orthogonalprojection", out var op) && op.ValueKind == JsonValueKind.Object)
            {
                if (op.TryGetProperty("width", out var wp) && wp.TryGetInt32(out int w) && w > 0) orthoW = w;
                if (op.TryGetProperty("height", out var hp) && hp.TryGetInt32(out int h) && h > 0) orthoH = h;
            }
        }

        if (!root.TryGetProperty("objects", out var objsProp) || objsProp.ValueKind != JsonValueKind.Array)
            return null;

        var allSpecs = new List<SceneLayerSpec>();
        foreach (var obj in objsProp.EnumerateArray())
        {
            if (obj.ValueKind != JsonValueKind.Object) continue;
            var spec = ParseObjectSpec(obj, fs, map);
            allSpecs.Add(spec);
            if (spec.Id != 0)
                bundle.AllObjectsById[spec.Id] = spec;
        }

        foreach (var spec in allSpecs)
        {
            if (string.IsNullOrEmpty(spec.ResolvedTexEntryPath) || spec.IsExcludedWidgetOrUtil)
                continue;
            if (!IsVisibleWithAncestors(spec, bundle.AllObjectsById))
                continue;
            if (!map.ContainsKey(spec.ResolvedTexEntryPath))
                continue;

            bundle.VisibleLayers.Add(spec);
        }

        if (bundle.VisibleLayers.Count < 2)
            return null;

        return new ScenePlan
        {
            CanvasWidth = orthoW,
            CanvasHeight = orthoH,
            DrawableLayerCount = bundle.VisibleLayers.Count
        };
    }

    private static SceneLayerSpec ParseObjectSpec(JsonElement obj, FileStream fs, Dictionary<string, PkgEntry> map)
    {
        var spec = new SceneLayerSpec
        {
            Id = obj.TryGetProperty("id", out var idP) && idP.TryGetInt32(out int idVal) ? idVal : 0,
            ParentId = obj.TryGetProperty("parent", out var parP) && parP.TryGetInt32(out int pVal) ? pVal : null,
            Name = obj.TryGetProperty("name", out var nmP) && nmP.ValueKind == JsonValueKind.String ? nmP.GetString() ?? "" : "",
            SelfVisible = ExtractBool(obj, "visible", defaultVal: true),
            Alpha = ExtractFloat(obj, "alpha", defaultVal: 1f),
            AttachmentName = obj.TryGetProperty("attachment", out var attP) && attP.ValueKind == JsonValueKind.String ? attP.GetString() : null
        };

        string lowerName = spec.Name.ToLowerInvariant();
        if (lowerName.Contains("开场") || lowerName.Contains("入场") || lowerName.Contains("intro")
            || lowerName.Contains("赞助") || lowerName.Contains("二维码")
            || lowerName.Contains("audio bar") || lowerName.Contains("audiobar") || lowerName.Contains("visualizer")
            || lowerName.Contains("album ") || lowerName.Contains("clock") || lowerName.Contains("时间") || lowerName.Contains("日期")
            || lowerName == "pow_fg")
        {
            spec.SelfVisible = false;
        }

        if (obj.TryGetProperty("animationlayers", out var animLayers) && animLayers.ValueKind == JsonValueKind.Array)
        {
            foreach (var al in animLayers.EnumerateArray())
            {
                bool alVis = ExtractBool(al, "visible", defaultVal: true);
                bool additive = ExtractBool(al, "additive", defaultVal: false);
                if (alVis && !additive && al.TryGetProperty("animation", out var animIdP) && animIdP.TryGetInt32(out int aid))
                {
                    spec.HasActiveNonAdditiveAnim = true;
                    spec.PrimaryAnimId = aid;
                    break;
                }
            }
        }

        if (TryExtractVec3(obj, "origin", out var org))
        {
            spec.Origin = new Vector2(org.X, org.Y);
            spec.HasOrigin = true;
        }

        if (TryExtractVec2(obj, "size", out var sz))
        {
            spec.Size = sz;
            spec.HasSize = true;
        }

        if (TryExtractVec3(obj, "scale", out var sc))
            spec.Scale = sc;

        if (TryExtractVec3(obj, "angles", out var ang))
            spec.AngleZRad = ang.Z;

        if (TryExtractVec3(obj, "color", out var col))
            spec.ColorTint = col;

        if (obj.TryGetProperty("image", out var imgP) && imgP.ValueKind == JsonValueKind.String)
        {
            string modelPath = (imgP.GetString() ?? "").Replace('\\', '/');
            spec.ImageModelPath = modelPath;

            // Exclude utility layers and imported Steam Workshop third-party widgets/effects (music players, shader clouds, clocks)
            if (modelPath.Contains("util/", StringComparison.OrdinalIgnoreCase)
                || modelPath.Contains("composelayer", StringComparison.OrdinalIgnoreCase)
                || modelPath.Contains("effectcompose", StringComparison.OrdinalIgnoreCase)
                || modelPath.Contains("workshop/", StringComparison.OrdinalIgnoreCase))
            {
                spec.IsExcludedWidgetOrUtil = true;
            }
            else if (map.TryGetValue(modelPath, out var mdlEntry))
            {
                using var mdlDoc = ReadJsonEntry(fs, mdlEntry);
                if (mdlDoc != null)
                {
                    var mRoot = mdlDoc.RootElement;
                    if (mRoot.TryGetProperty("fullscreen", out var fsP) && fsP.ValueKind == JsonValueKind.True)
                        spec.IsExcludedWidgetOrUtil = true;

                    if (mRoot.TryGetProperty("puppet", out var pupP) && pupP.ValueKind == JsonValueKind.String)
                        spec.PuppetMdlPath = (pupP.GetString() ?? "").Replace('\\', '/');

                    if (mRoot.TryGetProperty("material", out var matP) && matP.ValueKind == JsonValueKind.String)
                    {
                        string matPath = (matP.GetString() ?? "").Replace('\\', '/');
                        if (matPath.Contains("workshop/", StringComparison.OrdinalIgnoreCase))
                        {
                            spec.IsExcludedWidgetOrUtil = true;
                        }
                        else if (map.TryGetValue(matPath, out var matEntry))
                        {
                            using var matDoc = ReadJsonEntry(fs, matEntry);
                            if (matDoc != null && matDoc.RootElement.TryGetProperty("passes", out var passes)
                                && passes.ValueKind == JsonValueKind.Array && passes.GetArrayLength() > 0)
                            {
                                var pass0 = passes[0];
                                if (pass0.TryGetProperty("blending", out var blP) && blP.ValueKind == JsonValueKind.String)
                                    spec.Blending = (blP.GetString() ?? "normal").ToLowerInvariant();

                                if (pass0.TryGetProperty("textures", out var texArr)
                                    && texArr.ValueKind == JsonValueKind.Array && texArr.GetArrayLength() > 0
                                    && texArr[0].ValueKind == JsonValueKind.String)
                                {
                                    string rawTexName = (texArr[0].GetString() ?? "").Replace('\\', '/');
                                    if (!string.IsNullOrWhiteSpace(rawTexName)
                                        && !rawTexName.StartsWith("_rt_", StringComparison.OrdinalIgnoreCase)
                                        && !rawTexName.Contains("workshop/", StringComparison.OrdinalIgnoreCase))
                                    {
                                        string candidate = rawTexName.StartsWith("materials/", StringComparison.OrdinalIgnoreCase)
                                            ? rawTexName
                                            : "materials/" + rawTexName;
                                        if (!candidate.EndsWith(".tex", StringComparison.OrdinalIgnoreCase))
                                            candidate += ".tex";
                                        spec.ResolvedTexEntryPath = candidate;
                                    }
                                }
                            }
                        }
                    }
                }
            }
        }

        return spec;
    }

    private static bool IsVisibleWithAncestors(SceneLayerSpec spec, Dictionary<int, SceneLayerSpec> byId)
    {
        var cur = spec;
        int guard = 0;
        while (cur != null && guard++ < 16)
        {
            if (!cur.SelfVisible) return false;
            if (cur.ParentId.HasValue && byId.TryGetValue(cur.ParentId.Value, out var parent))
                cur = parent;
            else
                break;
        }
        return true;
    }

    private static void ComputeWorldTransform(
        SceneLayerSpec spec,
        int canvasW,
        int canvasH,
        Dictionary<int, SceneLayerSpec> byId,
        FileStream fs,
        Dictionary<string, PkgEntry> map,
        Dictionary<string, PuppetModelData> puppetCache,
        out Vector2 worldOrigin,
        out Vector2 worldScale,
        out float worldAngleRad)
    {
        var chain = new List<SceneLayerSpec>();
        var cur = spec;
        int guard = 0;
        while (cur != null && guard++ < 16)
        {
            chain.Add(cur);
            if (cur.ParentId.HasValue && byId.TryGetValue(cur.ParentId.Value, out var par))
                cur = par;
            else
                break;
        }
        chain.Reverse();

        var root = chain[0];
        worldOrigin = root.HasOrigin ? root.Origin : new Vector2(canvasW * 0.5f, canvasH * 0.5f);
        worldScale = new Vector2(root.Scale.X, root.Scale.Y);
        worldAngleRad = root.AngleZRad;

        for (int i = 1; i < chain.Count; i++)
        {
            var parent = chain[i - 1];
            var child = chain[i];

            Vector2 attachOffset = Vector2.Zero;
            if (!string.IsNullOrEmpty(child.AttachmentName) && !string.IsNullOrEmpty(parent.PuppetMdlPath))
            {
                var pData = GetOrLoadPuppet(parent.PuppetMdlPath, parent.PrimaryAnimId, fs, map, puppetCache);
                if (pData.Attachments.TryGetValue(child.AttachmentName, out var foundAtt))
                    attachOffset = foundAtt;
            }

            Vector2 local = (child.HasOrigin ? child.Origin : Vector2.Zero) + attachOffset;
            float sx = local.X * worldScale.X;
            float sy = local.Y * worldScale.Y;

            float cos = MathF.Cos(worldAngleRad);
            float sin = MathF.Sin(worldAngleRad);
            Vector2 rotated = new(sx * cos - sy * sin, sx * sin + sy * cos);

            worldOrigin += rotated;
            worldScale = new Vector2(worldScale.X * child.Scale.X, worldScale.Y * child.Scale.Y);
            worldAngleRad += child.AngleZRad;
        }
    }

    private static PuppetModelData GetOrLoadPuppet(
        string puppetPath,
        int? animId,
        FileStream fs,
        Dictionary<string, PkgEntry> map,
        Dictionary<string, PuppetModelData> cache)
    {
        string key = $"{puppetPath}|{animId ?? -1}";
        if (cache.TryGetValue(key, out var existing))
            return existing;

        var data = new PuppetModelData();
        cache[key] = data;

        if (!map.TryGetValue(puppetPath, out var entry) || entry.Length < 64)
            return data;

        try
        {
            byte[] mb = PkgReader.ReadEntryBytes(fs, entry);
            int mdlsIdx = FindAsciiTag(mb, "MDLS");
            int mdatIdx = FindAsciiTag(mb, "MDAT");
            int mdlaIdx = FindAsciiTag(mb, "MDLA");

            // 1. Parse MDLS rest skeleton
            var boneParents = new List<int>();
            var restWorldMats = new List<float[]>();

            if (mdlsIdx >= 0)
            {
                int p = FindZero(mb, mdlsIdx) + 1;
                if (p + 8 <= mb.Length)
                {
                    int boneCount = BitConverter.ToInt32(mb, p + 4);
                    p += 8;
                    for (int b = 0; b < boneCount && b < 512 && p + 13 <= mb.Length; b++)
                    {
                        p += 1;
                        int parentIdx = BitConverter.ToInt32(mb, p + 4);
                        int matByteSize = BitConverter.ToInt32(mb, p + 8);
                        p += 12;
                        if (matByteSize < 64 || p + matByteSize > mb.Length) break;

                        float[] localMat = ReadFloat16(mb, p);
                        p += matByteSize;
                        int nul = FindZero(mb, p);
                        if (nul < 0) break;
                        p = nul + 1;

                        boneParents.Add(parentIdx);
                        float[] worldMat = (parentIdx >= 0 && parentIdx < restWorldMats.Count)
                            ? Mul4x4(restWorldMats[parentIdx], localMat)
                            : localMat;
                        restWorldMats.Add(worldMat);
                    }
                }
            }

            // 2. Parse MDLA frame 0 pose if animation is active
            List<float[]> activeWorldMats = restWorldMats;
            bool parsedAnimPose = false;

            if (animId.HasValue && mdlaIdx >= 0 && restWorldMats.Count > 0)
            {
                int p = FindZero(mb, mdlaIdx) + 1;
                if (p + 8 <= mb.Length)
                {
                    int animCount = BitConverter.ToInt32(mb, p + 4);
                    p += 8;
                    for (int a = 0; a < animCount && a < 32 && p + 16 <= mb.Length; a++)
                    {
                        int curAnimId = BitConverter.ToInt32(mb, p);
                        p += 8;
                        int n1 = FindZero(mb, p);
                        if (n1 < 0) break;
                        p = n1 + 1;
                        int n2 = FindZero(mb, p);
                        if (n2 < 0) break;
                        p = n2 + 1;
                        if (p + 16 > mb.Length) break;

                        int trackCount = BitConverter.ToInt32(mb, p + 12);
                        p += 16;

                        bool useThis = curAnimId == animId.Value || animCount == 1;
                        var poseWorlds = useThis ? new List<float[]>(trackCount) : null;

                        for (int j = 0; j < trackCount && j < 512 && p + 8 <= mb.Length; j++)
                        {
                            int byteLen = BitConverter.ToInt32(mb, p + 4);
                            p += 8;
                            if (byteLen < 36 || p + byteLen > mb.Length) { p = mb.Length; break; }

                            if (useThis && j < boneParents.Count)
                            {
                                float tx = BitConverter.ToSingle(mb, p);
                                float ty = BitConverter.ToSingle(mb, p + 4);
                                float rz = BitConverter.ToSingle(mb, p + 20);
                                float sx = BitConverter.ToSingle(mb, p + 24);
                                float sy = BitConverter.ToSingle(mb, p + 28);

                                float[] localPose = Build2DTransform(tx, ty, rz, sx, sy);
                                int par = boneParents[j];
                                float[] worldPose = (par >= 0 && par < poseWorlds!.Count)
                                    ? Mul4x4(poseWorlds[par], localPose)
                                    : localPose;
                                poseWorlds!.Add(worldPose);
                            }

                            p += byteLen;
                        }

                        if (useThis && poseWorlds != null && poseWorlds.Count == restWorldMats.Count)
                        {
                            activeWorldMats = poseWorlds;
                            parsedAnimPose = true;
                            break;
                        }
                    }
                }
            }

            // 3. Parse MDAT attachments using activeWorldMats (animated pose if available, else rest pose!)
            if (mdatIdx >= 0)
            {
                int ap = FindZero(mb, mdatIdx) + 1;
                if (ap + 6 <= mb.Length)
                {
                    ushort attCount = BitConverter.ToUInt16(mb, ap + 4);
                    ap += 6;
                    for (int i = 0; i < attCount && i < 256 && ap + 68 <= mb.Length; i++)
                    {
                        ushort boneIdx = BitConverter.ToUInt16(mb, ap);
                        ap += 2;
                        int nul = FindZero(mb, ap);
                        if (nul < 0) break;
                        string attName = Encoding.UTF8.GetString(mb, ap, nul - ap);
                        ap = nul + 1;
                        if (ap + 64 > mb.Length) break;

                        float[] attMat = ReadFloat16(mb, ap);
                        ap += 64;

                        float[] world = (boneIdx < activeWorldMats.Count)
                            ? Mul4x4(activeWorldMats[boneIdx], attMat)
                            : attMat;
                        data.Attachments[attName] = new Vector2(world[12], world[13]);
                    }
                }
            }

            // 4. Parse MDLV 2D mesh vertices & indices when animated pose is active
            if (parsedAnimPose && mb.Length > 64 && Encoding.ASCII.GetString(mb, 0, 4) == "MDLV")
            {
                int matStart = 21;
                int matNul = FindZero(mb, matStart);
                int vHdr = matNul + 1 + 28;
                if (matNul > 0 && vHdr + 8 <= mb.Length)
                {
                    uint vFmt = BitConverter.ToUInt32(mb, vHdr);
                    int vBytes = BitConverter.ToInt32(mb, vHdr + 4);
                    int vStart = vHdr + 8;
                    int iHdr = vStart + vBytes;

                    if (vFmt == 0x0180000FU && vBytes > 0 && vBytes % 80 == 0 && iHdr + 4 <= mb.Length)
                    {
                        int vCount = vBytes / 80;
                        int iBytes = BitConverter.ToInt32(mb, iHdr);
                        int iStart = iHdr + 4;

                        if (iBytes > 0 && iBytes % 6 == 0 && iStart + iBytes <= mb.Length)
                        {
                            var verts = new VertexData[vCount];
                            for (int i = 0; i < vCount; i++)
                            {
                                int vp = vStart + i * 80;
                                verts[i] = new VertexData
                                {
                                    X = BitConverter.ToSingle(mb, vp),
                                    Y = BitConverter.ToSingle(mb, vp + 4),
                                    B0 = BitConverter.ToInt32(mb, vp + 40),
                                    B1 = BitConverter.ToInt32(mb, vp + 44),
                                    B2 = BitConverter.ToInt32(mb, vp + 48),
                                    B3 = BitConverter.ToInt32(mb, vp + 52),
                                    W0 = BitConverter.ToSingle(mb, vp + 56),
                                    W1 = BitConverter.ToSingle(mb, vp + 60),
                                    W2 = BitConverter.ToSingle(mb, vp + 64),
                                    W3 = BitConverter.ToSingle(mb, vp + 68),
                                    U = BitConverter.ToSingle(mb, vp + 72),
                                    V = BitConverter.ToSingle(mb, vp + 76)
                                };
                            }

                            int iCount = iBytes / 2;
                            var indices = new ushort[iCount];
                            Buffer.BlockCopy(mb, iStart, indices, 0, iBytes);

                            var skins = new float[restWorldMats.Count][];
                            for (int b = 0; b < restWorldMats.Count; b++)
                            {
                                float[] invBind = InvertAffine2D(restWorldMats[b]);
                                skins[b] = Mul4x4(activeWorldMats[b], invBind);
                            }

                            data.Vertices = verts;
                            data.Indices = indices;
                            data.SkinMatrices = skins;
                            data.HasValidMeshAndPose = true;
                        }
                    }
                }
            }
        }
        catch
        {
            // Fallback safely if unknown puppet version
        }

        return data;
    }

    private static float[] Build2DTransform(float tx, float ty, float rzRad, float sx, float sy)
    {
        float cos = MathF.Cos(rzRad);
        float sin = MathF.Sin(rzRad);
        var m = new float[16];
        m[0] = cos * sx;
        m[1] = sin * sx;
        m[4] = -sin * sy;
        m[5] = cos * sy;
        m[10] = 1f;
        m[12] = tx;
        m[13] = ty;
        m[15] = 1f;
        return m;
    }

    private static float[] InvertAffine2D(float[] m)
    {
        float a = m[0], b = m[1], c = m[4], d = m[5], tx = m[12], ty = m[13];
        float det = a * d - b * c;
        var inv = new float[16];
        inv[10] = 1f;
        inv[15] = 1f;
        if (Math.Abs(det) < 1e-7f)
        {
            inv[0] = 1f;
            inv[5] = 1f;
            inv[12] = -tx;
            inv[13] = -ty;
            return inv;
        }
        float invDet = 1f / det;
        inv[0] = d * invDet;
        inv[1] = -b * invDet;
        inv[4] = -c * invDet;
        inv[5] = a * invDet;
        inv[12] = -(inv[0] * tx + inv[4] * ty);
        inv[13] = -(inv[1] * tx + inv[5] * ty);
        return inv;
    }

    private static float[] ReadFloat16(byte[] buf, int offset)
    {
        var m = new float[16];
        Buffer.BlockCopy(buf, offset, m, 0, 64);
        return m;
    }

    private static float[] Mul4x4(float[] a, float[] b)
    {
        var c = new float[16];
        for (int col = 0; col < 4; col++)
        {
            for (int row = 0; row < 4; row++)
            {
                c[col * 4 + row] =
                    a[0 * 4 + row] * b[col * 4 + 0] +
                    a[1 * 4 + row] * b[col * 4 + 1] +
                    a[2 * 4 + row] * b[col * 4 + 2] +
                    a[3 * 4 + row] * b[col * 4 + 3];
            }
        }
        return c;
    }

    private static int FindAsciiTag(byte[] buf, string prefix4)
    {
        byte b0 = (byte)prefix4[0], b1 = (byte)prefix4[1], b2 = (byte)prefix4[2], b3 = (byte)prefix4[3];
        int limit = buf.Length - 10;
        for (int i = 0; i < limit; i++)
        {
            if (buf[i] == b0 && buf[i + 1] == b1 && buf[i + 2] == b2 && buf[i + 3] == b3 && buf[i + 8] == 0)
                return i;
        }
        return -1;
    }

    private static int FindZero(byte[] buf, int start)
    {
        for (int i = start; i < buf.Length; i++)
        {
            if (buf[i] == 0) return i;
        }
        return -1;
    }

    private static void ApplyColorTint(Image<Rgba32> img, Vector3 tint)
    {
        float rMul = Math.Clamp(tint.X, 0f, 2f);
        float gMul = Math.Clamp(tint.Y, 0f, 2f);
        float bMul = Math.Clamp(tint.Z, 0f, 2f);

        img.ProcessPixelRows(acc =>
        {
            for (int y = 0; y < acc.Height; y++)
            {
                var row = acc.GetRowSpan(y);
                for (int x = 0; x < row.Length; x++)
                {
                    ref Rgba32 p = ref row[x];
                    p.R = (byte)Math.Clamp((int)(p.R * rMul), 0, 255);
                    p.G = (byte)Math.Clamp((int)(p.G * gMul), 0, 255);
                    p.B = (byte)Math.Clamp((int)(p.B * bMul), 0, 255);
                }
            }
        });
    }

    private static Dictionary<string, PkgEntry> BuildEntryMap(List<PkgEntry> entries)
    {
        var d = new Dictionary<string, PkgEntry>(entries.Count, StringComparer.OrdinalIgnoreCase);
        foreach (var e in entries)
            d[e.FullPath] = e;
        return d;
    }

    private static JsonDocument? ReadJsonEntry(FileStream fs, PkgEntry entry)
    {
        if (entry.Length <= 0 || entry.Length > 16 * 1024 * 1024) return null;
        try
        {
            byte[] raw = PkgReader.ReadEntryBytes(fs, entry);
            return JsonDocument.Parse(raw, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip
            });
        }
        catch
        {
            return null;
        }
    }

    private static bool ExtractBool(JsonElement obj, string prop, bool defaultVal)
    {
        if (!obj.TryGetProperty(prop, out var p)) return defaultVal;
        if (p.ValueKind == JsonValueKind.True) return true;
        if (p.ValueKind == JsonValueKind.False) return false;
        if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty("value", out var v))
        {
            if (v.ValueKind == JsonValueKind.True) return true;
            if (v.ValueKind == JsonValueKind.False) return false;
        }
        return defaultVal;
    }

    private static float ExtractFloat(JsonElement obj, string prop, float defaultVal)
    {
        if (!obj.TryGetProperty(prop, out var p)) return defaultVal;
        if (p.ValueKind == JsonValueKind.Number && p.TryGetSingle(out float f)) return f;
        if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty("value", out var v)
            && v.ValueKind == JsonValueKind.Number && v.TryGetSingle(out float vf)) return vf;
        return defaultVal;
    }

    private static bool TryExtractVec2(JsonElement obj, string prop, out Vector2 vec)
    {
        vec = default;
        string? s = ExtractStringOrValueString(obj, prop);
        if (string.IsNullOrWhiteSpace(s)) return false;
        string[] parts = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 2) return false;
        if (float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) &&
            float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y))
        {
            vec = new Vector2(x, y);
            return true;
        }
        return false;
    }

    private static bool TryExtractVec3(JsonElement obj, string prop, out Vector3 vec)
    {
        vec = default;
        string? s = ExtractStringOrValueString(obj, prop);
        if (string.IsNullOrWhiteSpace(s)) return false;
        string[] parts = s.Split(' ', StringSplitOptions.RemoveEmptyEntries);
        if (parts.Length < 3) return false;
        if (float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) &&
            float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y) &&
            float.TryParse(parts[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float z))
        {
            vec = new Vector3(x, y, z);
            return true;
        }
        return false;
    }

    private static string? ExtractStringOrValueString(JsonElement obj, string prop)
    {
        if (!obj.TryGetProperty(prop, out var p)) return null;
        if (p.ValueKind == JsonValueKind.String) return p.GetString();
        if (p.ValueKind == JsonValueKind.Object && p.TryGetProperty("value", out var v) && v.ValueKind == JsonValueKind.String)
            return v.GetString();
        return null;
    }
}
