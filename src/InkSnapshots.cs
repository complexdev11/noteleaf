using System.Collections.Generic;
using System.IO;
using System.Windows.Ink;

// Each edit owns its appended stroke. Older undo entries and duplicated pages may share ancestors.
internal sealed class InkSnapshot
{
    private InkSnapshot parent;
    private Stroke appended;
    private byte[] bytes;
    private readonly object sync = new object();
    private volatile int count;
    internal int Count { get { return count; } }

    internal InkSnapshot(byte[] encoded) { bytes = encoded; count = -1; }

    private InkSnapshot(InkSnapshot previous, Stroke stroke)
    {
        parent = previous;
        appended = stroke.Clone();
        count = (previous == null ? 0 : previous.Count) + 1;
    }

    internal static InkSnapshot Append(InkSnapshot previous, Stroke stroke) { return new InkSnapshot(previous, stroke); }

    internal static InkSnapshot Capture(StrokeCollection strokes)
    {
        return strokes.Count == 0 ? null : new InkSnapshot(Encode(strokes)) { count = strokes.Count };
    }

    internal byte[] Serialize()
    {
        lock (sync)
        {
            if (appended != null)
            {
                bytes = Encode(Restore());
                parent = null;
                appended = null;
            }
            return bytes;
        }
    }

    internal StrokeCollection Restore()
    {
        var tail = new Stack<Stroke>();
        var node = this;
        byte[] root = null;
        while (node != null)
        {
            var current = node;
            lock (current.sync)
            {
                if (current.appended == null)
                {
                    root = current.bytes;
                    break;
                }
                tail.Push(current.appended);
                node = current.parent;
            }
        }
        var strokes = new StrokeCollection();
        if (root != null)
            using (var stream = new MemoryStream(root, false)) strokes = new StrokeCollection(stream);
        foreach (var stroke in tail) strokes.Add(stroke.Clone());
        count = strokes.Count;
        return strokes;
    }

    private static byte[] Encode(StrokeCollection strokes)
    {
        using (var stream = new MemoryStream())
        {
            strokes.Save(stream, true);
            return stream.ToArray();
        }
    }
}
