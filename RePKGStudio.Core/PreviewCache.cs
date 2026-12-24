namespace RePKGStudio.Core;

public sealed class PreviewCache(long budget = 64L * 1024 * 1024)
{
    private readonly LinkedList<string> order = new();
    private readonly Dictionary<string,(LinkedListNode<string> Node,(byte[] Bytes,string Mime) Value)> entries = new();
    private long used;
    public bool TryGet(string key,out (byte[] Bytes,string Mime) value)
    {
        lock (order)
        {
            if (!entries.TryGetValue(key,out var hit)) { value = default; return false; }
            order.Remove(hit.Node);
            order.AddFirst(hit.Node);
            value = hit.Value;
            return true;
        }
    }
    public void Put(string key,(byte[] Bytes,string Mime) value)
    {
        lock (order)
        {
            if (value.Bytes.Length > budget || entries.ContainsKey(key)) return;
            while (used + value.Bytes.Length > budget || entries.Count >= 512)
            {
                var oldest = order.Last!.Value;
                used -= entries[oldest].Value.Bytes.Length;
                entries.Remove(oldest);
                order.RemoveLast();
            }
            entries.Add(key,(order.AddFirst(key),value));
            used += value.Bytes.Length;
        }
    }
}
