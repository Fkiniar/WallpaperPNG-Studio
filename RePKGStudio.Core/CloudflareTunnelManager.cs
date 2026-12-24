using System.Diagnostics;
using System.Net.Http.Headers;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;

namespace RePKGStudio.Core;

public sealed class CloudflareTunnelManager : IDisposable
{
    private const string WinDownloadUrl = "https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-windows-amd64.exe";
    private const string LinuxDownloadUrl = "https://github.com/cloudflare/cloudflared/releases/latest/download/cloudflared-linux-amd64";

    private static readonly Regex TryCloudflareRegex = new(
        @"https://[a-zA-Z0-9-]+\.trycloudflare\.com",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private Process? _process;
    private IntPtr _winJobHandle = IntPtr.Zero;
    private int _boundPort;
    private readonly SemaphoreSlim _gate = new(1, 1);

    public string? PublicHttpsUrl { get; private set; }
    public bool IsTunnelActive => _process != null && !_process.HasExited && !string.IsNullOrEmpty(PublicHttpsUrl);

    public static string GetToolBinaryPath()
    {
        if (OperatingSystem.IsWindows())
        {
            string dir = Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                "WallpaperPNG",
                "tools");
            return Path.Combine(dir, "cloudflared.exe");
        }
        else
        {
            string home = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
            return Path.Combine(home, ".cache", "WallpaperPNG", "cloudflared");
        }
    }

    public static bool IsBinaryInstalled()
    {
        string path = GetToolBinaryPath();
        return File.Exists(path) && new FileInfo(path).Length > 5 * 1024 * 1024;
    }

    // Called only from an explicit user-confirmed installation.
    public async Task InstallAsync(Action<long, long>? progress, CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (IsBinaryInstalled()) return;
            string path = GetToolBinaryPath();
            try { await Task.Run(() => DownloadCloudflaredBinaryAsync(path, progress, ct), ct).ConfigureAwait(false); }
            finally { if (File.Exists(path + ".tmp")) File.Delete(path + ".tmp"); }
        }
        finally { _gate.Release(); }
    }

    public async Task UninstallAsync()
    {
        await _gate.WaitAsync();
        try
        {
            if (_process is { HasExited: false } running)
            {
                running.Kill(entireProcessTree: true);
                if (!await Task.Run(() => running.WaitForExit(5000)).ConfigureAwait(false))
                    throw new IOException("跨网工具未能退出，请稍后再试。");
            }
            StopTunnelInternal();
            string path = GetToolBinaryPath();
            File.Delete(path + ".tmp");
            File.Delete(path);
        }
        finally { _gate.Release(); }
    }

    public async Task<string> StartOrGetTunnelAsync(
        int localPort,
        Action<string>? onStatus = null,
        CancellationToken ct = default)
    {
        await _gate.WaitAsync(ct);
        try
        {
            if (IsTunnelActive && _boundPort == localPort && PublicHttpsUrl != null)
                return PublicHttpsUrl;

            StopTunnelInternal();

            string binPath = GetToolBinaryPath();
            if (!IsBinaryInstalled())
                throw new FileNotFoundException("未安装跨网工具，请点击跨网并确认下载。");

            onStatus?.Invoke("正在建立跨网连接…");

            var tcs = new TaskCompletionSource<string>(TaskCreationOptions.RunContinuationsAsynchronously);
            var psi = new ProcessStartInfo
            {
                FileName = binPath,
                // Use --protocol http2 (TCP 443) instead of QUIC (UDP 7844) because campus networks often block UDP!
                Arguments = $"tunnel --url http://127.0.0.1:{localPort} --no-autoupdate --protocol http2",
                CreateNoWindow = true,
                UseShellExecute = false,
                RedirectStandardError = true,
                RedirectStandardOutput = true
            };

            var proc = new Process { StartInfo = psi, EnableRaisingEvents = true };
            void InspectLine(string? line)
            {
                if (string.IsNullOrEmpty(line)) return;
                var m = TryCloudflareRegex.Match(line);
                if (m.Success)
                {
                    tcs.TrySetResult(m.Value.TrimEnd('/'));
                }
            }

            proc.ErrorDataReceived += (_, ev) => InspectLine(ev.Data);
            proc.OutputDataReceived += (_, ev) => InspectLine(ev.Data);
            proc.Exited += (_, _) =>
            {
                tcs.TrySetException(new InvalidOperationException("加密隧道进程意外退出，请检查电脑是否已联网。"));
            };

            if (!proc.Start())
                throw new InvalidOperationException("无法启动 cloudflared 隧道组件。");

            if (OperatingSystem.IsWindows())
            {
                BindProcessToKillOnCloseJob(proc.Handle);
            }

            proc.BeginErrorReadLine();
            proc.BeginOutputReadLine();

            _process = proc;
            _boundPort = localPort;

            using var timeoutCts = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeoutCts.CancelAfter(TimeSpan.FromSeconds(28));

            try
            {
                await using (timeoutCts.Token.Register(() =>
                    tcs.TrySetException(new TimeoutException("连接 Cloudflare 穿透节点超时（若校园网拦截了该节点，建议使用旁边的「Windows 电脑移动热点 192.168.137.1」极速直连）。"))))
                {
                    string url = await tcs.Task.ConfigureAwait(false);
                    PublicHttpsUrl = url;
                    return url;
                }
            }
            catch
            {
                StopTunnelInternal();
                throw;
            }
        }
        finally
        {
            _gate.Release();
        }
    }

    private static async Task DownloadCloudflaredBinaryAsync(
        string targetPath,
        Action<long, long>? onProgress,
        CancellationToken ct)
    {
        string? dir = Path.GetDirectoryName(targetPath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);

        string tmpPath = targetPath + ".tmp";
        if (File.Exists(tmpPath))
        {
            try { File.Delete(tmpPath); } catch { }
        }

        string url = OperatingSystem.IsWindows() ? WinDownloadUrl : LinuxDownloadUrl;
        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(8) };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("WallpaperPNG-Studio", AutoUpdater.CurrentVersionString));

        using var resp = await client.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, ct);
        resp.EnsureSuccessStatusCode();

        long total = resp.Content.Headers.ContentLength ?? 39_000_000L;
        await using (var net = await resp.Content.ReadAsStreamAsync(ct))
        await using (var fs = new FileStream(tmpPath, FileMode.Create, FileAccess.Write, FileShare.None, 65536, useAsync: true))
        {
            byte[] buf = new byte[65536];
            long done = 0;
            long lastReport = 0;
            while (true)
            {
                int n = await net.ReadAsync(buf, ct);
                if (n <= 0) break;
                await fs.WriteAsync(buf.AsMemory(0, n), ct);
                done += n;
                if (done - lastReport >= 131072 || done == total)
                {
                    lastReport = done;
                    onProgress?.Invoke(done, total);
                }
            }
        }

        if (OperatingSystem.IsWindows())
        {
            AutoUpdater.VerifyValidWindowsPeExecutable(tmpPath, resp.Content.Headers.ContentLength ?? 0);
            if (new FileInfo(tmpPath).Length <= 5 * 1024 * 1024)
                throw new InvalidDataException("跨网工具下载不完整，请重试。");
        }
        else
        {
            if (new FileInfo(tmpPath).Length < 5 * 1024 * 1024)
                throw new InvalidDataException("下载的隧道组件体积不完整。");
        }

        File.Move(tmpPath, targetPath, overwrite: true);

        if (!OperatingSystem.IsWindows())
        {
            try { Process.Start("chmod", $"+x \"{targetPath}\"")?.WaitForExit(); } catch { }
        }
    }

    public void StopTunnel()
    {
        _gate.Wait();
        try
        {
            StopTunnelInternal();
        }
        finally
        {
            _gate.Release();
        }
    }

    private void StopTunnelInternal()
    {
        PublicHttpsUrl = null;
        if (_process != null)
        {
            try
            {
                if (!_process.HasExited)
                    _process.Kill(entireProcessTree: true);
            }
            catch { }
            try { _process.Dispose(); } catch { }
            _process = null;
        }
    }

    private void BindProcessToKillOnCloseJob(IntPtr processHandle)
    {
        try
        {
            if (_winJobHandle == IntPtr.Zero)
            {
                _winJobHandle = CreateJobObject(IntPtr.Zero, null);
                if (_winJobHandle != IntPtr.Zero)
                {
                    var info = new JOBOBJECT_EXTENDED_LIMIT_INFORMATION
                    {
                        BasicLimitInformation = new JOBOBJECT_BASIC_LIMIT_INFORMATION
                        {
                            LimitFlags = 0x2000 // JOB_OBJECT_LIMIT_KILL_ON_JOB_CLOSE
                        }
                    };
                    int len = Marshal.SizeOf<JOBOBJECT_EXTENDED_LIMIT_INFORMATION>();
                    IntPtr ptr = Marshal.AllocHGlobal(len);
                    try
                    {
                        Marshal.StructureToPtr(info, ptr, false);
                        SetInformationJobObject(_winJobHandle, 9, ptr, (uint)len);
                    }
                    finally
                    {
                        Marshal.FreeHGlobal(ptr);
                    }
                }
            }

            if (_winJobHandle != IntPtr.Zero)
            {
                AssignProcessToJobObject(_winJobHandle, processHandle);
            }
        }
        catch
        {
            // Non-fatal fallback
        }
    }

    public void Dispose()
    {
        StopTunnelInternal();
        if (_winJobHandle != IntPtr.Zero && OperatingSystem.IsWindows())
        {
            try { CloseHandle(_winJobHandle); } catch { }
            _winJobHandle = IntPtr.Zero;
        }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern IntPtr CreateJobObject(IntPtr lpJobAttributes, string? lpName);

    [DllImport("kernel32.dll")]
    private static extern bool SetInformationJobObject(IntPtr hJob, int JobObjectInfoClass, IntPtr lpJobObjectInfo, uint cbJobObjectInfoLength);

    [DllImport("kernel32.dll")]
    private static extern bool AssignProcessToJobObject(IntPtr hJob, IntPtr hProcess);

    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr hObject);

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_BASIC_LIMIT_INFORMATION
    {
        public long PerProcessUserTimeLimit;
        public long PerJobUserTimeLimit;
        public uint LimitFlags;
        public UIntPtr MinimumWorkingSetSize;
        public UIntPtr MaximumWorkingSetSize;
        public uint ActiveProcessLimit;
        public UIntPtr Affinity;
        public uint PriorityClass;
        public uint SchedulingClass;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct IO_COUNTERS
    {
        public ulong ReadOperationCount, WriteOperationCount, OtherOperationCount;
        public ulong ReadTransferCount, WriteTransferCount, OtherTransferCount;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct JOBOBJECT_EXTENDED_LIMIT_INFORMATION
    {
        public JOBOBJECT_BASIC_LIMIT_INFORMATION BasicLimitInformation;
        public IO_COUNTERS IoInfo;
        public UIntPtr ProcessMemoryLimit;
        public UIntPtr JobMemoryLimit;
        public UIntPtr PeakProcessMemoryUsed;
        public UIntPtr PeakJobMemoryUsed;
    }
}
