using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using BeamScribe.Core.Editing;
using BeamScribe.Core.Geometry;
using BeamScribe.Core.Models;
using Xunit;

namespace BeamScribe.Core.Tests;

public class HoverHitTestingAndSelectionQueryTests
{
    private static bool BaselineIsShapeLayerVisible(LaserDocument doc, ShapeItem shape)
    {
        foreach (var (leaf, _) in shape.EnumerateLeafShapesWithTransform())
        {
            var layer = doc.GetLayer(leaf.LayerId);
            if (layer == null || layer.IsVisible) return true;
        }
        return false;
    }

    private static ShapeItem? BaselineHitTestShape(LaserDocument doc, Point2D world, double hitTolMm)
    {
        for (int i = doc.Shapes.Count - 1; i >= 0; i--)
        {
            var s = doc.Shapes[i];
            if (!s.IsVisible || !BaselineIsShapeLayerVisible(doc, s)) continue;
            if (s.HitTest(world, hitTolMm))
            {
                return s;
            }
        }
        return null;
    }

    private static List<Guid> BaselineCollectMarquee(LaserDocument doc, Rect2D box)
    {
        var hits = new List<Guid>();
        foreach (var s in doc.Shapes)
        {
            if (!s.IsVisible || !BaselineIsShapeLayerVisible(doc, s)) continue;
            var sb = s.GetWorldBounds();
            if (!sb.IsEmpty && box.Intersects(sb))
            {
                hits.Add(s.Id);
            }
        }
        return hits;
    }

    private static LaserDocument CreateComplexScene()
    {
        var doc = LaserDocument.CreateDefault();
        var visibleLayer = doc.Layers[0];
        var hiddenLayer = new LaserLayer { Name = "Hidden", ColorHex = "#2563EB", Order = 1, IsVisible = false };
        var visibleLayer2 = new LaserLayer { Name = "Visible 2", ColorHex = "#059669", Order = 2, IsVisible = true };
        doc.Layers.Add(hiddenLayer);
        doc.Layers.Add(visibleLayer2);

        // Overlapping flat shapes to verify back-to-front z-order
        var bottomRect = new RectangleShape
        {
            Name = "BottomVisible",
            LayerId = visibleLayer.Id,
            LocalWidth = 30,
            LocalHeight = 30,
            Transform = Matrix2D.CreateTranslation(10, 10)
        };
        var topVisibleRect = new RectangleShape
        {
            Name = "TopVisible",
            LayerId = visibleLayer2.Id,
            LocalWidth = 20,
            LocalHeight = 20,
            Transform = Matrix2D.CreateTranslation(25, 25)
        };
        var topHiddenLayerRect = new RectangleShape
        {
            Name = "TopHiddenLayer",
            LayerId = hiddenLayer.Id,
            LocalWidth = 20,
            LocalHeight = 20,
            Transform = Matrix2D.CreateTranslation(25, 25)
        };
        var invisibleShape = new RectangleShape
        {
            Name = "InvisibleShape",
            LayerId = visibleLayer.Id,
            IsVisible = false,
            LocalWidth = 40,
            LocalHeight = 40,
            Transform = Matrix2D.CreateTranslation(5, 5)
        };

        // Missing layer ID (null layer -> treated as visible)
        var missingLayerShape = new RectangleShape
        {
            Name = "MissingLayer",
            LayerId = Guid.NewGuid(),
            LocalWidth = 15,
            LocalHeight = 15,
            Transform = Matrix2D.CreateTranslation(80, 10)
        };

        // Nested mixed-visibility group (one visible leaf + one hidden-layer leaf)
        var mixedGroup = new GroupShape
        {
            Name = "MixedGroup",
            LayerId = hiddenLayer.Id,
            Transform = Matrix2D.CreateTranslation(120, 10),
            Children = new List<ShapeItem>
            {
                new RectangleShape
                {
                    Name = "MixedHiddenLeaf",
                    LayerId = hiddenLayer.Id,
                    LocalWidth = 15,
                    LocalHeight = 15
                },
                new GroupShape
                {
                    Name = "MixedInnerGroup",
                    LayerId = hiddenLayer.Id,
                    Transform = Matrix2D.CreateTranslation(25, 0),
                    Children = new List<ShapeItem>
                    {
                        new RectangleShape
                        {
                            Name = "MixedVisibleLeaf",
                            LayerId = visibleLayer.Id,
                            LocalWidth = 15,
                            LocalHeight = 15
                        }
                    }
                }
            }
        };

        // Fully hidden group (all leaves on hidden layers)
        var fullyHiddenGroup = new GroupShape
        {
            Name = "FullyHiddenGroup",
            LayerId = visibleLayer.Id,
            Transform = Matrix2D.CreateTranslation(200, 10),
            Children = new List<ShapeItem>
            {
                new RectangleShape
                {
                    Name = "HiddenLeaf1",
                    LayerId = hiddenLayer.Id,
                    LocalWidth = 20,
                    LocalHeight = 20
                },
                new GroupShape
                {
                    Name = "HiddenInnerGroup",
                    LayerId = visibleLayer.Id,
                    Children = new List<ShapeItem>
                    {
                        new RectangleShape
                        {
                            Name = "HiddenLeaf2",
                            LayerId = hiddenLayer.Id,
                            LocalWidth = 20,
                            LocalHeight = 20,
                            Transform = Matrix2D.CreateTranslation(10, 10)
                        }
                    }
                }
            }
        };

        // Group whose only visible-layer leaf has IsVisible = false
        var invisibleChildGroup = new GroupShape
        {
            Name = "InvisibleChildGroup",
            LayerId = visibleLayer.Id,
            Transform = Matrix2D.CreateTranslation(260, 10),
            Children = new List<ShapeItem>
            {
                new RectangleShape
                {
                    Name = "InvisibleVisibleLayerLeaf",
                    LayerId = visibleLayer.Id,
                    IsVisible = false,
                    LocalWidth = 20,
                    LocalHeight = 20
                },
                new RectangleShape
                {
                    Name = "VisibleHiddenLayerLeaf",
                    LayerId = hiddenLayer.Id,
                    IsVisible = true,
                    LocalWidth = 20,
                    LocalHeight = 20
                }
            }
        };

        // Empty group
        var emptyGroup = new GroupShape
        {
            Name = "EmptyGroup",
            LayerId = visibleLayer.Id,
            Transform = Matrix2D.CreateTranslation(320, 10)
        };

        doc.Shapes.Add(bottomRect);
        doc.Shapes.Add(topVisibleRect);
        doc.Shapes.Add(topHiddenLayerRect);
        doc.Shapes.Add(invisibleShape);
        doc.Shapes.Add(missingLayerShape);
        doc.Shapes.Add(mixedGroup);
        doc.Shapes.Add(fullyHiddenGroup);
        doc.Shapes.Add(invisibleChildGroup);
        doc.Shapes.Add(emptyGroup);

        return doc;
    }

    [Fact]
    public void HitTestShape_MatchesBaselineAcrossOverlappingShapesNestedGroupsHiddenLayersAndMissingLayerIds()
    {
        var doc = CreateComplexScene();
        var tester = new DocumentHitTester();
        double hitTolMm = 2.0;

        var probePoints = new[]
        {
            new Point2D(0, 0),
            new Point2D(15, 15),   // bottomRect only
            new Point2D(30, 30),   // overlap of bottomRect, topVisibleRect, topHiddenLayerRect -> topVisibleRect
            new Point2D(44, 44),   // topVisibleRect edge
            new Point2D(46.5, 46.5), // within hitTolMm of topVisibleRect
            new Point2D(85, 15),   // missingLayerShape
            new Point2D(125, 15),  // mixedGroup hidden-layer leaf (group still interactive)
            new Point2D(150, 15),  // mixedGroup visible-layer nested leaf
            new Point2D(210, 20),  // fullyHiddenGroup -> null
            new Point2D(270, 20),  // invisibleChildGroup -> null
            new Point2D(320, 10),  // emptyGroup -> null
            new Point2D(500, 500)  // empty canvas -> null
        };

        foreach (var pt in probePoints)
        {
            var expected = BaselineHitTestShape(doc, pt, hitTolMm);
            var actual = tester.HitTestShape(doc, pt, hitTolMm);
            Assert.Same(expected, actual);
        }
    }

    [Fact]
    public void CollectShapesInMarquee_MatchesBaselineAcrossGroupsHiddenLayersAndMissingLayerIds()
    {
        var doc = CreateComplexScene();
        var tester = new DocumentHitTester();

        var boxes = new[]
        {
            Rect2D.FromMinMax(0, 0, 400, 100),
            Rect2D.FromMinMax(12, 12, 35, 35),
            Rect2D.FromMinMax(75, 5, 165, 30),
            Rect2D.FromMinMax(195, 5, 350, 40),
            Rect2D.FromMinMax(500, 500, 600, 600)
        };

        var actual = new List<Guid>();
        foreach (var box in boxes)
        {
            actual.Clear();
            var expected = BaselineCollectMarquee(doc, box);
            tester.CollectShapesInMarquee(doc, box, actual);
            Assert.Equal(expected, actual);
        }
    }

    [Fact]
    public void HitTestShape_ReflectsDirectMutationsToLayersLayerVisibilityAndShapes()
    {
        var doc = LaserDocument.CreateDefault();
        var layer = doc.Layers[0];
        var rect = new RectangleShape
        {
            LayerId = layer.Id,
            LocalWidth = 20,
            LocalHeight = 20,
            Transform = Matrix2D.CreateTranslation(10, 10)
        };
        doc.Shapes.Add(rect);

        var tester = new DocumentHitTester();
        var pt = new Point2D(20, 20);

        Assert.Same(rect, tester.HitTestShape(doc, pt, 2.0));

        // Direct mutation of LaserLayer.IsVisible
        layer.IsVisible = false;
        Assert.Null(tester.HitTestShape(doc, pt, 2.0));

        layer.IsVisible = true;
        Assert.Same(rect, tester.HitTestShape(doc, pt, 2.0));

        // Removing the layer makes rect.LayerId missing -> treated as visible
        doc.Layers.Remove(layer);
        Assert.Same(rect, tester.HitTestShape(doc, pt, 2.0));

        // Adding a new hidden layer with the same ID hides it again
        doc.Layers.Add(new LaserLayer { Id = layer.Id, Name = "Replaced", IsVisible = false });
        Assert.Null(tester.HitTestShape(doc, pt, 2.0));

        // Adding a new visible shape on top is immediately hit
        var topLayer = new LaserLayer { Name = "Top", IsVisible = true };
        doc.Layers.Add(topLayer);
        var topRect = new RectangleShape
        {
            LayerId = topLayer.Id,
            LocalWidth = 20,
            LocalHeight = 20,
            Transform = Matrix2D.CreateTranslation(10, 10)
        };
        doc.Shapes.Add(topRect);
        Assert.Same(topRect, tester.HitTestShape(doc, pt, 2.0));
    }

    [Fact]
    public void HitTestShape_RejectsOutOfBoundsShapesBeforeLayerLookupAndPolylineEvaluation()
    {
        var doc = CreateFlatDocument(shapeCount: 500, layerCount: 50);

        // Warm bounds only (without building world polylines)
        foreach (var s in doc.Shapes)
        {
            _ = s.GetWorldBounds();
            Assert.False(s.HasCachedWorldPolylines());
        }

        var tester = new DocumentHitTester();
        var hit = tester.HitTestShape(doc, new Point2D(-500, -500), 2.0);

        Assert.Null(hit);
        Assert.Equal(500, tester.LastBoundsCulledShapeCount);
        Assert.Equal(0, tester.LastLayerVisibilityCheckCount);
        Assert.Equal(0, tester.LastLayerMapBuildCount);
        Assert.All(doc.Shapes, s => Assert.False(s.HasCachedWorldPolylines()));
    }

    [Fact]
    public void HitTestShape_ZeroAllocationsAndSingleLayerMapBuild_OnFlatShapesAndHiddenGroups()
    {
        // Scenario 1: 5,000 flat shapes across 50 layers, idle hover miss
        var flatDoc = CreateFlatDocument(shapeCount: 5_000, layerCount: 50);
        foreach (var s in flatDoc.Shapes) _ = s.GetWorldBounds();

        var tester = new DocumentHitTester();
        var missPoint = new Point2D(-250, -250);

        // Warmup
        Assert.Null(tester.HitTestShape(flatDoc, missPoint, 2.0));

        long beforeFlat = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            Assert.Null(tester.HitTestShape(flatDoc, missPoint, 2.0));
        }
        long flatAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeFlat;

        Assert.Equal(0, flatAlloc);
        Assert.Equal(5_000, tester.LastBoundsCulledShapeCount);
        Assert.Equal(0, tester.LastLayerVisibilityCheckCount);
        Assert.Equal(0, tester.LastLayerMapBuildCount);

        // Scenario 2: 500 hidden groups of 10 leaves across 50 layers, all overlapping pointer
        var groupDoc = CreateHiddenGroupsDocument(groupCount: 500, leavesPerGroup: 10, layerCount: 50);
        foreach (var s in groupDoc.Shapes) _ = s.GetWorldBounds();

        var centerPoint = new Point2D(25, 25);

        // Warmup (sizes the reusable _layerVisibility dictionary once)
        Assert.Null(tester.HitTestShape(groupDoc, centerPoint, 2.0));

        long beforeGroups = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 50; i++)
        {
            Assert.Null(tester.HitTestShape(groupDoc, centerPoint, 2.0));
        }
        long groupAlloc = GC.GetAllocatedBytesForCurrentThread() - beforeGroups;

        Assert.Equal(0, groupAlloc);
        Assert.Equal(1, tester.LastLayerMapBuildCount);
        Assert.Equal(500, tester.LastLayerVisibilityCheckCount);
    }

    [Fact]
    public void GetSelectionSummary_ComputesBoundsAndUnlockedStateWithZeroAllocations()
    {
        var doc = CreateFlatDocument(shapeCount: 5_000, layerCount: 10);
        foreach (var s in doc.Shapes) _ = s.GetWorldBounds();

        var lockedShape = doc.Shapes[0];
        lockedShape.IsLocked = true;
        var unlockedShape = doc.Shapes[1];
        unlockedShape.IsLocked = false;

        // Empty selection
        var emptyIds = new HashSet<Guid>();
        var emptySummary = DocumentEditor.GetSelectionSummary(doc, emptyIds);
        Assert.True(emptySummary.Bounds.IsEmpty);
        Assert.False(emptySummary.HasUnlockedShape);
        Assert.Equal(0, emptySummary.MatchedCount);

        // Single locked shape
        var lockedOnly = new HashSet<Guid> { lockedShape.Id };
        var lockedSummary = DocumentEditor.GetSelectionSummary(doc, lockedOnly);
        Assert.Equal(lockedShape.GetWorldBounds(), lockedSummary.Bounds);
        Assert.False(lockedSummary.HasUnlockedShape);
        Assert.Equal(1, lockedSummary.MatchedCount);

        // Mixed locked + unlocked shapes
        var mixedIds = new HashSet<Guid> { lockedShape.Id, unlockedShape.Id };
        var mixedSummary = DocumentEditor.GetSelectionSummary(doc, mixedIds);
        var expectedBounds = lockedShape.GetWorldBounds().Union(unlockedShape.GetWorldBounds());
        Assert.Equal(expectedBounds, mixedSummary.Bounds);
        Assert.True(mixedSummary.HasUnlockedShape);
        Assert.Equal(2, mixedSummary.MatchedCount);
        Assert.Equal(expectedBounds, DocumentEditor.GetSelectionBounds(doc, mixedIds));

        // Array input with stale ID
        var arraySummary = DocumentEditor.GetSelectionSummary(doc, new[] { lockedShape.Id, Guid.NewGuid() });
        Assert.Equal(lockedShape.GetWorldBounds(), arraySummary.Bounds);
        Assert.False(arraySummary.HasUnlockedShape);
        Assert.Equal(1, arraySummary.MatchedCount);

        // Zero allocations on repeated hover queries
        _ = DocumentEditor.GetSelectionSummary(doc, mixedIds);
        long before = GC.GetAllocatedBytesForCurrentThread();
        for (int i = 0; i < 100; i++)
        {
            var s = DocumentEditor.GetSelectionSummary(doc, mixedIds);
            Assert.True(s.HasUnlockedShape);
        }
        long alloc = GC.GetAllocatedBytesForCurrentThread() - before;
        Assert.Equal(0, alloc);
    }

    private static LaserDocument CreateFlatDocument(int shapeCount, int layerCount)
    {
        var doc = new LaserDocument();
        for (int l = 0; l < layerCount; l++)
        {
            doc.Layers.Add(new LaserLayer
            {
                Name = $"Layer {l:D2}",
                Order = l,
                IsVisible = true
            });
        }

        int cols = (int)Math.Ceiling(Math.Sqrt(shapeCount));
        for (int i = 0; i < shapeCount; i++)
        {
            int col = i % cols;
            int row = i / cols;
            doc.Shapes.Add(new RectangleShape
            {
                LayerId = doc.Layers[i % layerCount].Id,
                LocalWidth = 8,
                LocalHeight = 8,
                Transform = Matrix2D.CreateTranslation(col * 12.0, row * 12.0)
            });
        }

        return doc;
    }

    private static LaserDocument CreateHiddenGroupsDocument(int groupCount, int leavesPerGroup, int layerCount)
    {
        var doc = new LaserDocument();
        for (int l = 0; l < layerCount; l++)
        {
            doc.Layers.Add(new LaserLayer
            {
                Name = $"Hidden Layer {l:D2}",
                Order = l,
                IsVisible = false
            });
        }

        for (int g = 0; g < groupCount; g++)
        {
            var children = new List<ShapeItem>(leavesPerGroup);
            for (int c = 0; c < leavesPerGroup; c++)
            {
                children.Add(new RectangleShape
                {
                    LayerId = doc.Layers[(g * leavesPerGroup + c) % layerCount].Id,
                    LocalWidth = 50,
                    LocalHeight = 50,
                    Transform = Matrix2D.CreateTranslation(0, 0)
                });
            }

            doc.Shapes.Add(new GroupShape
            {
                LayerId = doc.Layers[g % layerCount].Id,
                Children = children
            });
        }

        return doc;
    }

    [Fact]
    public void HitTestShape_MixedOversizedAndTinyChildrenGroup_CompletesQuicklyAndHitsAccurately()
    {
        var template = LaserDocument.CreateDefault();
        var layerId = template.Layers[0].Id;

        var group = new GroupShape { Name = "DosGroup", LayerId = layerId };
        group.Children.Add(new RectangleShape
        {
            LayerId = layerId,
            LocalWidth = 10_000.0,
            LocalHeight = 10_000.0
        });
        group.Children.Add(new RectangleShape
        {
            LayerId = layerId,
            LocalWidth = 0.1,
            LocalHeight = 0.1,
            Transform = Matrix2D.CreateTranslation(10_050.0, 50.0)
        });
        for (int i = 0; i < 9_999; i++)
        {
            group.Children.Add(new RectangleShape
            {
                LayerId = layerId,
                LocalWidth = 0.1,
                LocalHeight = 0.1
            });
        }
        template.Shapes.Add(group);

        var doc = LaserDocument.DeserializeFromJson(template.SerializeToJson());
        var deserializedGroup = Assert.IsType<GroupShape>(doc.Shapes[0]);
        var bounds = deserializedGroup.GetWorldBounds();
        var centerProbe = new Point2D(bounds.X + bounds.Width * 0.5, bounds.Y + bounds.Height * 0.5);

        var tester = new DocumentHitTester();
        var sw = Stopwatch.StartNew();
        var centerHit = tester.HitTestShape(doc, centerProbe, 2.0);
        sw.Stop();

        Assert.True(sw.Elapsed.TotalMilliseconds < 100.0,
            $"Expected HitTestShape on mixed-size group to complete well under 100 ms, actual: {sw.Elapsed.TotalMilliseconds:F3} ms");
        Assert.Same(BaselineHitTestShape(doc, centerProbe, 2.0), centerHit);

        // Edge of the 10,000x10,000 mm large rectangle must hit
        Assert.Same(deserializedGroup, tester.HitTestShape(doc, new Point2D(0.0, 5_000.0), 2.0));
        // Small rectangle at origin must hit
        Assert.Same(deserializedGroup, tester.HitTestShape(doc, new Point2D(0.05, 0.05), 0.5));
        // Distant small rectangle outside the large rectangle must hit
        Assert.Same(deserializedGroup, tester.HitTestShape(doc, new Point2D(10_050.05, 50.05), 0.5));
        // Empty space between large rectangle and distant small rectangle must miss
        Assert.Null(tester.HitTestShape(doc, new Point2D(10_025.0, 50.0), 2.0));
    }

    [Fact]
    public void HitTestShape_ExtremeCoordinatesLargeToleranceAndNonFiniteInputs_DoNotOverflowOrHang()
    {
        var doc = LaserDocument.CreateDefault();
        var layerId = doc.Layers[0].Id;

        var group = new GroupShape { Name = "ExtremeGroup", LayerId = layerId };
        for (int i = 0; i < 64; i++)
        {
            group.Children.Add(new RectangleShape
            {
                LayerId = layerId,
                LocalWidth = 10.0,
                LocalHeight = 10.0,
                Transform = Matrix2D.CreateTranslation(i * 15.0, 0.0)
            });
        }

        // Child at extreme coordinate beyond int32 cell range
        group.Children.Add(new RectangleShape
        {
            LayerId = layerId,
            LocalWidth = 10.0,
            LocalHeight = 10.0,
            Transform = Matrix2D.CreateTranslation(1e12, 1e12)
        });
        doc.Shapes.Add(group);

        var tester = new DocumentHitTester();
        var sw = Stopwatch.StartNew();

        // Hit near origin cluster
        Assert.Same(group, tester.HitTestShape(doc, new Point2D(5.0, 0.0), 2.0));
        // Hit on extreme-coordinate child (triggers linear fallback without int overflow)
        Assert.Same(group, tester.HitTestShape(doc, new Point2D(1e12 + 5.0, 1e12), 2.0));
        // Miss far between them
        Assert.Null(tester.HitTestShape(doc, new Point2D(5e11, 5e11), 2.0));
        // Huge zoomed-out tolerance (triggers linear fallback instead of scanning millions of cells)
        Assert.Same(group, tester.HitTestShape(doc, new Point2D(500.0, 500.0), 1e6));
        Assert.Same(group, tester.HitTestShape(doc, new Point2D(5e11, 5e11), 1e12));
        // Non-finite probe points and tolerances must not throw or hang
        Assert.Null(tester.HitTestShape(doc, new Point2D(double.NaN, 0.0), 2.0));
        Assert.Null(tester.HitTestShape(doc, new Point2D(double.PositiveInfinity, 0.0), 2.0));
        Assert.Null(tester.HitTestShape(doc, new Point2D(5.0, 0.0), double.NaN));
        Assert.Null(tester.HitTestShape(doc, new Point2D(5.0, 0.0), double.PositiveInfinity));

        sw.Stop();
        Assert.True(sw.Elapsed.TotalMilliseconds < 100.0,
            $"Expected extreme-coordinate hit tests to complete quickly, actual: {sw.Elapsed.TotalMilliseconds:F3} ms");
    }
}
