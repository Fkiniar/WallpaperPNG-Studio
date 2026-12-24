using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using QRCoder;

namespace RePKGStudio.Core;

public sealed class LanEndpointInfo
{
    public string Ip { get; set; } = "";
    public string AdapterName { get; set; } = "";
    public string Label { get; set; } = "";
    public int Score { get; set; }
}

public static class NetworkHelper
{
    private static readonly string[] VirtualAdapterKeywords =
    {
        "wsl", "hyper-v", "vethernet", "vmware", "virtualbox", "vbox",
        "clash", "mihomo", "sing-box", "wintun", "tap-", "tun", "loopback",
        "docker", "bluetooth", "npcap", "radmin", "zerotier"
    };

    public static List<LanEndpointInfo> GetCandidateLanIps()
    {
        var list = new List<LanEndpointInfo>();

        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;

                var ipProps = ni.GetIPProperties();
                bool hasIpv4Gateway = ipProps.GatewayAddresses
                    .Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork && !IPAddress.Any.Equals(g.Address));

                string combinedName = $"{ni.Name} {ni.Description}".ToLowerInvariant();
                bool isTailscale = combinedName.Contains("tailscale");
                bool isVirtual = !isTailscale && VirtualAdapterKeywords.Any(k => combinedName.Contains(k));

                foreach (var ua in ipProps.UnicastAddresses)
                {
                    if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                    byte[] b = ua.Address.GetAddressBytes();
                    // Skip loopback 127.*, APIPA 169.254.*, and Clash fake-IP 198.18.*
                    if (b[0] == 127) continue;
                    if (b[0] == 169 && b[1] == 254) continue;
                    if (b[0] == 198 && (b[1] == 18 || b[1] == 19)) continue;

                    string ipStr = ua.Address.ToString();
                    bool isWinHotspot = (b[0] == 192 && b[1] == 168 && b[2] == 137 && b[3] == 1)
                        || combinedName.Contains("wi-fi direct");

                    int score = 0;
                    if (isWinHotspot) score += 300;
                    if (!isVirtual) score += 100;
                    if (hasIpv4Gateway) score += 80;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211) score += 40;
                    else if (ni.NetworkInterfaceType == NetworkInterfaceType.Ethernet) score += 25;

                    if (b[0] == 192 && b[1] == 168) score += 20;
                    else if (b[0] == 10) score += 15;
                    else if (isTailscale) score += 10;

                    string kindTag = isWinHotspot
                        ? "🔥 Windows 电脑移动热点 · 校园网极速直连"
                        : isTailscale
                            ? "Tailscale 异地组网"
                            : ni.NetworkInterfaceType == NetworkInterfaceType.Wireless80211
                                ? "Wi-Fi 无线局域网"
                                : isVirtual
                                    ? "虚拟网卡"
                                    : "有线局域网";

                    list.Add(new LanEndpointInfo
                    {
                        Ip = ipStr,
                        AdapterName = ni.Name,
                        Label = $"{ipStr} ({kindTag} · {ni.Name})",
                        Score = score
                    });
                }
            }
        }
        catch
        {
            // Fallback below
        }

        if (list.Count == 0)
        {
            list.Add(new LanEndpointInfo
            {
                Ip = "127.0.0.1",
                AdapterName = "Localhost",
                Label = "127.0.0.1 (仅本机测试)",
                Score = 1
            });
        }

        return list
            .GroupBy(x => x.Ip)
            .Select(g => g.OrderByDescending(x => x.Score).First())
            .OrderByDescending(x => x.Score)
            .ToList();
    }

    public static string GenerateQrDataUrl(string text)
    {
        using var gen = new QRCodeGenerator();
        using QRCodeData data = gen.CreateQrCode(text, QRCodeGenerator.ECCLevel.M);
        using var pngQr = new PngByteQRCode(data);
        byte[] pngBytes = pngQr.GetGraphic(
            pixelsPerModule: 12,
            darkColorRgba: new byte[] { 8, 51, 88, 255 },
            lightColorRgba: new byte[] { 255, 255, 255, 255 },
            drawQuietZones: true);
        return "data:image/png;base64," + Convert.ToBase64String(pngBytes);
    }
}
