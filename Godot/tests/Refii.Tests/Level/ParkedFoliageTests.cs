using GdUnit4;
using Refii.Level;
using static GdUnit4.Assertions;

namespace Refii.Tests.Level;

/// <summary>The GPU-culled plants of a region that is set aside and brought back.</summary>
[TestSuite]
public class ParkedFoliageTests
{
    private static Engine_GpuIndirectFoliage.BatchEntry Batch() => new()
    {
        Label = "plants",
        InstanceCount = 100,
        SurfaceCount = 1,
        MaxDrawDist = 28f,
        PendingSourceBytes = new byte[80],
    };

    [TestCase]
    public void AParkedBatchComesBackWithItsPlants()
    {
        Engine_GpuIndirectFoliage.DetachAllOnMainThread();
        Engine_GpuIndirectFoliage.BatchEntry batch = Batch();
        Engine_GpuIndirectFoliage.Register(batch);
        Engine_GpuIndirectFoliage.ParkedBatches? parked = Engine_GpuIndirectFoliage.ParkActiveBatches();
        // The region's nodes leave the tree after the parking, as GameWorld does it.
        Engine_GpuIndirectFoliage.DetachBatch(batch);
        AssertThat(Engine_GpuIndirectFoliage.ActiveBatchCount).IsEqual(0);

        Engine_GpuIndirectFoliage.RestoreParkedBatches(parked);
        AssertThat(Engine_GpuIndirectFoliage.ActiveBatchCount).IsEqual(1);
        AssertThat(batch.Detached).IsFalse();
        AssertThat(batch.PendingSourceBytes is not null).IsTrue();

        // Unparked again, leaving the tree is the end of it.
        Engine_GpuIndirectFoliage.DetachBatch(batch);
        AssertThat(Engine_GpuIndirectFoliage.ActiveBatchCount).IsEqual(0);
        AssertThat(batch.PendingSourceBytes is null).IsTrue();
    }

    [TestCase]
    public void ADiscardedRegionGivesItsPlantsUp()
    {
        Engine_GpuIndirectFoliage.DetachAllOnMainThread();
        Engine_GpuIndirectFoliage.BatchEntry batch = Batch();
        Engine_GpuIndirectFoliage.Register(batch);
        Engine_GpuIndirectFoliage.ParkedBatches? parked = Engine_GpuIndirectFoliage.ParkActiveBatches();
        Engine_GpuIndirectFoliage.DiscardParkedBatches(parked);
        AssertThat(batch.Detached).IsTrue();
        AssertThat(batch.PendingSourceBytes is null).IsTrue();
    }
}
