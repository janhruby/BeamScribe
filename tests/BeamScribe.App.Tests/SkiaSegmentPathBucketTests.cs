using BeamScribe.App.Controls;
using SkiaSharp;

namespace BeamScribe.App.Tests;

public class SkiaSegmentPathBucketTests
{
    [Fact]
    public void EmptyBucket_HasNoSegments_AndGetPathReturnsNull()
    {
        using var bucket = new SkiaSegmentPathBucket();

        Assert.False(bucket.HasSegments);
        Assert.Null(bucket.GetPath());
    }

    [Fact]
    public void GetPath_ReusesSnapshotUntilSegmentAdded()
    {
        using var bucket = new SkiaSegmentPathBucket();

        bucket.AddSegment(new SKPoint(10f, 20f), new SKPoint(50f, 20f));
        Assert.True(bucket.HasSegments);

        var first = bucket.GetPath();
        var second = bucket.GetPath();
        Assert.NotNull(first);
        Assert.Same(first, second);
        Assert.Equal(new SKRect(10f, 20f, 50f, 20f), first.Bounds);

        bucket.AddSegment(new SKPoint(50f, 20f), new SKPoint(80f, 60f));
        var updated = bucket.GetPath();
        Assert.NotNull(updated);
        Assert.NotSame(first, updated);
        Assert.Same(updated, bucket.GetPath());
        Assert.Equal(new SKRect(10f, 20f, 80f, 60f), updated.Bounds);
    }

    [Fact]
    public void Reset_HandlesEmptyState_AndClearsPopulatedStateForReuse()
    {
        using var bucket = new SkiaSegmentPathBucket();

        // Empty-state Reset is a safe no-op
        bucket.Reset();
        Assert.False(bucket.HasSegments);
        Assert.Null(bucket.GetPath());

        bucket.AddSegment(new SKPoint(0f, 0f), new SKPoint(25f, 35f));
        var first = bucket.GetPath();
        Assert.NotNull(first);

        bucket.Reset();
        Assert.False(bucket.HasSegments);
        Assert.Null(bucket.GetPath());

        // Second Reset on empty bucket remains safe
        bucket.Reset();
        Assert.False(bucket.HasSegments);
        Assert.Null(bucket.GetPath());

        // Bucket can be reused cleanly after Reset
        bucket.AddSegment(new SKPoint(5f, 15f), new SKPoint(45f, 55f));
        Assert.True(bucket.HasSegments);
        var rebuilt = bucket.GetPath();
        Assert.NotNull(rebuilt);
        Assert.Equal(new SKRect(5f, 15f, 45f, 55f), rebuilt.Bounds);
    }

    [Fact]
    public void Dispose_ResetsState_AndClearsCachedPath()
    {
        var bucket = new SkiaSegmentPathBucket();
        bucket.AddSegment(new SKPoint(0f, 0f), new SKPoint(100f, 100f));
        Assert.NotNull(bucket.GetPath());
        Assert.True(bucket.HasSegments);

        bucket.Dispose();

        Assert.False(bucket.HasSegments);
        Assert.Null(bucket.GetPath());

        // Idempotent disposal remains safe
        bucket.Dispose();
        Assert.False(bucket.HasSegments);
        Assert.Null(bucket.GetPath());
    }
}
