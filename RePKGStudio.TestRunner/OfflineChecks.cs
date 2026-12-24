using RePKGStudio.Core;
using System.Text;

static class OfflineChecks
{
    public static async Task Run()
    {
        var cache = new PreviewCache(4);
        cache.Put("a",(new byte[2],"png"));
        cache.Put("b",(new byte[2],"png"));
        cache.TryGet("a",out _);
        cache.Put("c",(new byte[2],"png"));
        if (cache.TryGet("b",out _) || !cache.TryGet("a",out _)) throw new Exception("LRU");
        string file = Path.GetTempFileName(), tex = file+".tex";
        const int n = 202 * 1024 * 1024;
        try
        {
            using (var fs = File.Create(file))
            {
                fs.SetLength(n);
                fs.Write(new byte[]{1,2});
                fs.Position = n-2;
                fs.Write(new byte[]{3,4});
            }
            using (var bw = new BinaryWriter(File.Create(tex)))
            {
                bw.Write(Encoding.ASCII.GetBytes("TEXV0005\0TEXI0001\0"));
                for (int i=0;i<7;i++) bw.Write(1);
                bw.Write(Encoding.ASCII.GetBytes("TEXB0004\0"));
                foreach (int i in new[]{1,35,1,1,1920,1080,0,16,16}) bw.Write(i);
                bw.Write(Enumerable.Range(0,16).Select(i=>(byte)i).ToArray());
            }
            using var server = new LanMobileServer(() => new MobileGallerySnapshot {
                Items = new() { new WallpaperItem { Id="test", VideoPath=file, PkgPath=tex, Title="测试" } }
            },()=>new byte[0]);
            int port = server.Start(29431);
            using var client = new HttpClient(new HttpClientHandler { UseProxy=false }) { Timeout=TimeSpan.FromSeconds(10) };
            async Task Check(string path,string range,int status,byte[] expected)
            {
                using var req = new HttpRequestMessage(HttpMethod.Get,$"http://127.0.0.1:{port}/api/{path}?id=test&k={server.AccessToken}&dl=1");
                req.Headers.TryAddWithoutValidation("Range","bytes="+range);
                using var res = await client.SendAsync(req,HttpCompletionOption.ResponseHeadersRead);
                if ((int)res.StatusCode!=status || res.Content.Headers.ContentLength!=expected.Length ||
                    !(await res.Content.ReadAsByteArrayAsync()).SequenceEqual(expected)) throw new Exception($"{range}: {res}");
                Console.WriteLine($"{path} {range} {status} OK");
            }
            await Check("video","0-1",206,[1,2]);
            await Check("video","-2",206,[3,4]);
            await Check("video",$"{n-2}-",206,[3,4]);
            await Check("video",$"{n}-",416,[]);
            await Check("pkgvideo","12-",206,[12,13,14,15]);
            using var probe = new HttpRequestMessage(HttpMethod.Get,$"http://127.0.0.1:{port}/api/video?id=test&k={server.AccessToken}");
            probe.Headers.Range = new(0,null);
            using var stream = await client.SendAsync(probe,HttpCompletionOption.ResponseHeadersRead);
            if (stream.Content.Headers.ContentLength != n || (await stream.Content.ReadAsStreamAsync()).ReadByte()!=1)
                throw new Exception("Open-ended stream");
            Console.WriteLine("202 MiB stream, LRU OK");
        }
        finally
        {
            for (int i=0;;i++)
            {
                try { File.Delete(file); File.Delete(tex); break; }
                catch (IOException) when (i<50) { await Task.Delay(50); }
            }
        }
    }
}
