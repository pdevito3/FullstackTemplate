namespace FullstackTemplate.Bff.Tests.Fakes;

using System.Collections;
using System.Collections.Concurrent;
using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;

/// <summary>
/// The spans that an OpenTelemetry in-memory exporter collects. The exporter adds each span on the thread that
/// exports it and takes no lock, so a copy of a plain list can race with an add. Tests read a
/// <see cref="Snapshot"/> instead.
/// </summary>
public sealed class ExportedSpans
{
    private readonly ConcurrentQueue<Activity> _spans = new();

    [SuppressMessage("Style", "IDE0028", Justification = "The collection wraps the queue. A collection expression copies it into a new list.")]
    public ExportedSpans() => ExporterTarget = new AddOnlyCollection(_spans);

    /// <summary>
    /// The collection to give to <c>AddInMemoryExporter</c>. It takes adds only.
    /// </summary>
    public ICollection<Activity> ExporterTarget { get; }

    /// <summary>
    /// A copy of the spans in export order. The exporter can add more while the caller reads the copy.
    /// </summary>
    public IReadOnlyList<Activity> Snapshot() => _spans.ToArray();

    private sealed class AddOnlyCollection(ConcurrentQueue<Activity> spans) : ICollection<Activity>
    {
        public int Count => spans.Count;

        public bool IsReadOnly => false;

        public void Add(Activity item) => spans.Enqueue(item);

        public void Clear() => throw new NotSupportedException();

        public bool Contains(Activity item) => throw new NotSupportedException();

        public void CopyTo(Activity[] array, int arrayIndex) => throw new NotSupportedException();

        public bool Remove(Activity item) => throw new NotSupportedException();

        public IEnumerator<Activity> GetEnumerator() => throw new NotSupportedException();

        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();
    }
}
