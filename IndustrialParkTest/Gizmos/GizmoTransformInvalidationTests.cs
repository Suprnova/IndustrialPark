using EvilHop;
using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Gizmos;
using SharpDX;
using System;
using System.Collections.Generic;
using Xunit;
using NumVector3 = System.Numerics.Vector3;

namespace IndustrialParkTest.Gizmos;

public class GizmoTransformInvalidationTests
{
    private static AssetHost CreateSimpleObjectHost(uint id, string name, NumVector3 position, NumVector3 rotation = default, NumVector3? scale = null)
    {
        var simp = new SimpleObjectAsset
        {
            Id = new AssetId(id),
            Name = name,
            Position = position,
            Angle = rotation,
            Scale = scale ?? NumVector3.One
        };
        return AssetHost.FromEvilHop(simp, GameVersion.BFBB, Platform.GameCube);
    }

    private static AssetHost CreateAttachedSoundHost(uint id, string name, uint attachId, NumVector3 position, bool positional = true, bool playFromEntity = true)
    {
        var sfx = new SoundFXAsset
        {
            Id = new AssetId(id),
            Name = name,
            Positional = positional,
            PlayFromEntity = playFromEntity,
            AttachId = new AssetId(attachId),
            Position = position,
            InnerRadius = 5f,
            OuterRadius = 10f
        };
        return AssetHost.FromEvilHop(sfx, GameVersion.BFBB, Platform.GameCube);
    }

    private static Ray CreatePickRay(GizmoBase gizmo)
    {
        Vector3 offset = gizmo.Type is GizmoType.Z or GizmoType.MinZ or GizmoType.ScaleZ
            ? new Vector3(-10f, 0f, 0f)
            : new Vector3(0f, 0f, -10f);
        Vector3 origin = gizmo.Position + offset;
        return new Ray(origin, Vector3.Normalize(gizmo.Position - origin));
    }

    [Fact]
    public void MouseMoveGizmos_500SyntheticMovesOnMixedSelection_ExecutesZeroAttachLookups()
    {
        const int pairCount = 25;
        const int moveCount = 500;

        var hosts = new List<AssetHost>(pairCount * 2);
        var entities = new List<SimpleObjectAsset>(pairCount);
        var soundHosts = new List<AssetHost>(pairCount);
        var entityById = new Dictionary<uint, SimpleObjectAsset>(pairCount);
        int attachLookupCalls = 0;

        for (int i = 0; i < pairCount; i++)
        {
            uint entityId = 0x71000001u + (uint)(i * 2);
            uint soundId = entityId + 1u;

            var entityHost = CreateSimpleObjectHost(entityId, $"MIXED_SIMP_{i}", new NumVector3(i * 2f, 1f, 2f));
            var entity = (SimpleObjectAsset)entityHost.EvilHopAsset;
            entityById[entityId] = entity;
            entities.Add(entity);
            hosts.Add(entityHost);

            var soundHost = CreateAttachedSoundHost(soundId, $"MIXED_SFX_{i}", entityId, new NumVector3(i * 2f, 1f, 2f));
            EvilHopHostLookups.SetAttachPositionLookup(soundHost, id =>
            {
                attachLookupCalls++;
                return entityById.TryGetValue(id, out var target) ? target.Position : null;
            });
            soundHosts.Add(soundHost);
            hosts.Add(soundHost);
        }

        try
        {
            var manager = new GizmoManager(() => hosts)
            {
                CurrentGizmoMode = GizmoMode.Position
            };

            // Initial RefreshSelectedHosts resolves each attached sound once.
            Assert.Equal(pairCount, attachLookupCalls);

            var camPos = new Vector3(0f, 0f, -20f);
            var gizmos = manager.UpdateActiveGizmos(camPos, out _);
            Assert.NotNull(gizmos);

            manager.TrySelectGizmo(CreatePickRay(gizmos[0]));
            Assert.True(manager.IsMovingGizmo);

            // Reset lookup counter before the 500 drag moves.
            attachLookupCalls = 0;

            for (int move = 0; move < moveCount; move++)
            {
                manager.MouseMoveGizmos(Matrix.Identity, deltaX: 1, deltaY: 0, grid: false);
                var updated = manager.UpdateActiveGizmos(camPos, out _);
                Assert.NotNull(updated);
            }

            Assert.Equal(0, attachLookupCalls);
            Assert.Equal(50f, entities[0].Position.X, 3);
            Assert.Equal((pairCount - 1) * 2f + 50f, entities[pairCount - 1].Position.X, 3);
        }
        finally
        {
            for (int i = 0; i < soundHosts.Count; i++)
                EvilHopHostLookups.Clear(soundHosts[i]);
        }
    }

    [Fact]
    public void FinishGizmoMovement_AfterMovementDrag_RefreshesAttachmentStateOnceForSubsequentScaleMode()
    {
        const uint entityId = 0x72000001u;
        const uint soundId = 0x72000002u;

        var entityHost = CreateSimpleObjectHost(entityId, "DRAG_ATTACH_SIMP", new NumVector3(10f, 2f, 3f));
        var entity = (SimpleObjectAsset)entityHost.EvilHopAsset;

        var soundHost = CreateAttachedSoundHost(soundId, "DRAG_ATTACH_SFX", entityId, NumVector3.Zero);
        int attachLookupCalls = 0;
        EvilHopHostLookups.SetAttachPositionLookup(soundHost, id =>
        {
            attachLookupCalls++;
            return id == entityId ? entity.Position : null;
        });

        try
        {
            // Place soundHost first so Scale mode selects it as the primary scalable target.
            var hosts = new List<AssetHost> { soundHost, entityHost };
            var manager = new GizmoManager(() => hosts)
            {
                CurrentGizmoMode = GizmoMode.Position
            };
            Assert.Equal(1, attachLookupCalls);

            var camPos = new Vector3(10f, 2f, -20f);
            var posGizmos = manager.UpdateActiveGizmos(camPos, out _);
            Assert.NotNull(posGizmos);

            manager.TrySelectGizmo(CreatePickRay(posGizmos[0]));
            Assert.True(manager.IsMovingGizmo);

            attachLookupCalls = 0;
            for (int i = 0; i < 5; i++)
            {
                manager.MouseMoveGizmos(Matrix.Identity, deltaX: 10, deltaY: 0, grid: false);
                Assert.NotNull(manager.UpdateActiveGizmos(camPos, out _));
            }

            Assert.Equal(0, attachLookupCalls);
            Assert.Equal(15f, entity.Position.X, 3);

            // Finishing a movement drag refreshes attachment state once.
            manager.FinishGizmoMovement();
            Assert.False(manager.IsMovingGizmo);
            Assert.Equal(1, attachLookupCalls);

            // Redundant FinishGizmoMovement when inactive performs no additional lookup.
            manager.FinishGizmoMovement();
            Assert.Equal(1, attachLookupCalls);

            // Subsequent Scale mode uses the refreshed attached entity position without another lookup.
            manager.CurrentGizmoMode = GizmoMode.Scale;
            var scaleGizmos = manager.UpdateActiveGizmos(camPos, out _);
            Assert.NotNull(scaleGizmos);
            Assert.Equal(1, attachLookupCalls);
            Assert.Equal(new Vector3(15f, 2f, 3f), scaleGizmos[3].Position);
        }
        finally
        {
            EvilHopHostLookups.Clear(soundHost);
        }
    }

    [Fact]
    public void FinishGizmoMovement_WithoutAppliedMovement_DoesNotRefreshAttachmentState()
    {
        const uint entityId = 0x73000001u;
        const uint soundId = 0x73000002u;

        var entityHost = CreateSimpleObjectHost(entityId, "NO_MOVE_SIMP", new NumVector3(4f, 5f, 6f));
        var entity = (SimpleObjectAsset)entityHost.EvilHopAsset;

        var soundHost = CreateAttachedSoundHost(soundId, "NO_MOVE_SFX", entityId, NumVector3.Zero);
        int attachLookupCalls = 0;
        EvilHopHostLookups.SetAttachPositionLookup(soundHost, id =>
        {
            attachLookupCalls++;
            return id == entityId ? entity.Position : null;
        });

        try
        {
            var hosts = new List<AssetHost> { soundHost, entityHost };
            var manager = new GizmoManager(() => hosts)
            {
                CurrentGizmoMode = GizmoMode.Position
            };

            var camPos = new Vector3(4f, 5f, -20f);
            var posGizmos = manager.UpdateActiveGizmos(camPos, out _);
            Assert.NotNull(posGizmos);

            manager.TrySelectGizmo(CreatePickRay(posGizmos[0]));
            Assert.True(manager.IsMovingGizmo);

            attachLookupCalls = 0;
            manager.MouseMoveGizmos(Matrix.Identity, deltaX: 0, deltaY: 0, grid: false);
            manager.FinishGizmoMovement();

            Assert.False(manager.IsMovingGizmo);
            Assert.Equal(0, attachLookupCalls);
        }
        finally
        {
            EvilHopHostLookups.Clear(soundHost);
        }
    }

    [Fact]
    public void InvalidatePlacementCache_ExternalPropertyEdits_RebuildsCapabilityBucketsAndRefreshesAttachmentState()
    {
        const uint resolvedAttachId = 0x74000001u;
        const uint unresolvedAttachId = 0x74000099u;

        var soundHost = CreateAttachedSoundHost(
            id: 0x74000002u,
            name: "EXTERNAL_EDIT_SFX",
            attachId: resolvedAttachId,
            position: new NumVector3(1f, 2f, 3f),
            positional: true,
            playFromEntity: true);
        var sfx = (SoundFXAsset)soundHost.EvilHopAsset;

        int attachLookupCalls = 0;
        NumVector3? attachedPos = new NumVector3(20f, 30f, 40f);
        EvilHopHostLookups.SetAttachPositionLookup(soundHost, id =>
        {
            attachLookupCalls++;
            return id == resolvedAttachId ? attachedPos : null;
        });

        try
        {
            var calculator = new GizmoPlacementCalculator();
            calculator.RefreshSelectedHosts([soundHost]);
            Assert.Empty(calculator.SelectedMovableTargets);
            Assert.Single(calculator.SelectedScalableTargets);
            Assert.Equal(1, attachLookupCalls);

            // External edit: Positional true -> false removes sound from scalable and movable buckets.
            sfx.Positional = false;
            calculator.InvalidatePlacementCache();
            Assert.Empty(calculator.SelectedMovableTargets);
            Assert.Empty(calculator.SelectedScalableTargets);
            Assert.Equal(1, attachLookupCalls);

            // External edit: Positional false -> true and AttachId -> unresolved makes sound movable and scalable.
            sfx.Positional = true;
            sfx.AttachId = new AssetId(unresolvedAttachId);
            calculator.InvalidatePlacementCache();
            Assert.Single(calculator.SelectedMovableTargets);
            Assert.Single(calculator.SelectedScalableTargets);
            Assert.Equal(2, attachLookupCalls);

            // External edit: AttachId back to resolved entity with updated position refreshes attachment state.
            attachedPos = new NumVector3(100f, 200f, 300f);
            sfx.AttachId = new AssetId(resolvedAttachId);
            calculator.InvalidatePlacementCache();
            Assert.Empty(calculator.SelectedMovableTargets);
            Assert.Single(calculator.SelectedScalableTargets);
            Assert.Equal(3, attachLookupCalls);

            var scaleGizmos = calculator.UpdateActiveGizmos(GizmoMode.Scale, new Vector3(100f, 200f, 280f), out _);
            Assert.NotNull(scaleGizmos);
            Assert.Equal(new Vector3(100f, 200f, 300f), scaleGizmos[3].Position);
            Assert.Equal(3, attachLookupCalls);
        }
        finally
        {
            EvilHopHostLookups.Clear(soundHost);
        }
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void UpdateActiveGizmos_AfterTransformOnlyInvalidation_AllocatesZeroBytesPerMove()
    {
        const int entityCount = 25;
        var hosts = new List<AssetHost>(entityCount);
        var entities = new List<SimpleObjectAsset>(entityCount);

        for (int i = 0; i < entityCount; i++)
        {
            uint entityId = 0x75000001u + (uint)i;
            var entityHost = CreateSimpleObjectHost(entityId, $"ALLOC_SIMP_{i}", new NumVector3(i * 3f, 0f, 0f));
            entities.Add((SimpleObjectAsset)entityHost.EvilHopAsset);
            hosts.Add(entityHost);
        }

        var calculator = new GizmoPlacementCalculator();
        calculator.RefreshSelectedHosts(hosts);
        var camPos = new Vector3(0f, 0f, -25f);
        float step = 0f;

        GizmoMode[] modes = [GizmoMode.Position, GizmoMode.Rotation, GizmoMode.Scale, GizmoMode.PositionLocal];
        for (int m = 0; m < modes.Length; m++)
        {
            GizmoMode mode = modes[m];
            AllocationAssert.ZeroBytes(
                beforeEach: () =>
                {
                    step += 0.25f;
                    entities[0].Position = new NumVector3(step, 0f, 0f);
                    calculator.InvalidatePlacementTransform();
                },
                action: () =>
                {
                    _ = calculator.UpdateActiveGizmos(mode, camPos, out _);
                });
        }
    }

    [Fact]
    public void InvalidatePlacementTransform_AllModes_ProducesIdenticalPlacementToFullInvalidation()
    {
        var camPos = new Vector3(5f, 10f, -30f);

        static (GizmoPlacementCalculator Calc, SimpleObjectAsset Simp1, SimpleObjectAsset Simp2, AssetHost SoundHost) CreatePair(uint idBase)
        {
            var simpHost1 = CreateSimpleObjectHost(idBase, "PARITY_SIMP_1", new NumVector3(1f, 2f, 3f), new NumVector3(15f, 30f, 45f), new NumVector3(1f, 1.5f, 2f));
            var simpHost2 = CreateSimpleObjectHost(idBase + 1u, "PARITY_SIMP_2", new NumVector3(7f, -4f, 9f), new NumVector3(5f, 10f, 15f), new NumVector3(2f, 2f, 2f));
            var simp1 = (SimpleObjectAsset)simpHost1.EvilHopAsset;
            var simp2 = (SimpleObjectAsset)simpHost2.EvilHopAsset;

            var soundHost = CreateAttachedSoundHost(idBase + 2u, "PARITY_SFX", idBase, NumVector3.Zero);
            EvilHopHostLookups.SetAttachPositionLookup(soundHost, id => id == idBase ? simp1.Position : null);

            var calc = new GizmoPlacementCalculator();
            calc.RefreshSelectedHosts([simpHost1, simpHost2, soundHost]);
            return (calc, simp1, simp2, soundHost);
        }

        static (GizmoPlacementCalculator Calc, SimpleObjectAsset Simp) CreateSingle(uint id)
        {
            var simpHost = CreateSimpleObjectHost(id, "PARITY_SINGLE_SIMP", new NumVector3(3f, 4f, 5f), new NumVector3(25f, 40f, 10f), new NumVector3(1.2f, 1.4f, 1.6f));
            var simp = (SimpleObjectAsset)simpHost.EvilHopAsset;
            var calc = new GizmoPlacementCalculator();
            calc.RefreshSelectedHosts([simpHost]);
            return (calc, simp);
        }

        var fastMulti = CreatePair(0x76000001u);
        var fullMulti = CreatePair(0x76000101u);
        var fastSingle = CreateSingle(0x76000201u);
        var fullSingle = CreateSingle(0x76000301u);

        try
        {
            static void AssertPlacementEqual(GizmoPlacementCalculator a, GizmoPlacementCalculator b, GizmoMode mode, Vector3 cameraPosition)
            {
                var gizmosA = a.UpdateActiveGizmos(mode, cameraPosition, out bool sortA);
                var gizmosB = b.UpdateActiveGizmos(mode, cameraPosition, out bool sortB);

                Assert.Equal(sortB, sortA);
                Assert.Equal(b.IsTriggerGizmo, a.IsTriggerGizmo);
                Assert.Equal(gizmosB == null, gizmosA == null);
                if (gizmosA == null)
                    return;

                Assert.Equal(gizmosB.Length, gizmosA.Length);
                for (int i = 0; i < gizmosA.Length; i++)
                {
                    Assert.Equal(gizmosB[i].Type, gizmosA[i].Type);
                    Assert.Equal(gizmosB[i].Position, gizmosA[i].Position);
                    Assert.Equal(gizmosB[i].Rotation, gizmosA[i].Rotation);
                }
            }

            // Multi-target parity across Position, Rotation, Scale, PositionLocal after simulated drag transforms
            GizmoMode[] modes = [GizmoMode.Position, GizmoMode.Rotation, GizmoMode.Scale, GizmoMode.PositionLocal];
            for (int step = 1; step <= 5; step++)
            {
                var deltaPos = new NumVector3(step * 1.5f, step * -0.5f, step * 0.75f);
                var deltaRot = new NumVector3(step * 7f, step * 3f, step * 2f);
                var nextScale = new NumVector3(1f + step * 0.1f, 1.5f + step * 0.1f, 2f + step * 0.1f);

                fastMulti.Simp1.Position = new NumVector3(1f, 2f, 3f) + deltaPos;
                fastMulti.Simp2.Position = new NumVector3(7f, -4f, 9f) + deltaPos;
                fastMulti.Simp1.Angle = new NumVector3(15f, 30f, 45f) + deltaRot;
                fastMulti.Simp1.Scale = nextScale;

                fullMulti.Simp1.Position = new NumVector3(1f, 2f, 3f) + deltaPos;
                fullMulti.Simp2.Position = new NumVector3(7f, -4f, 9f) + deltaPos;
                fullMulti.Simp1.Angle = new NumVector3(15f, 30f, 45f) + deltaRot;
                fullMulti.Simp1.Scale = nextScale;

                fastSingle.Simp.Position = new NumVector3(3f, 4f, 5f) + deltaPos;
                fastSingle.Simp.Angle = new NumVector3(25f, 40f, 10f) + deltaRot;
                fastSingle.Simp.Scale = nextScale;

                fullSingle.Simp.Position = new NumVector3(3f, 4f, 5f) + deltaPos;
                fullSingle.Simp.Angle = new NumVector3(25f, 40f, 10f) + deltaRot;
                fullSingle.Simp.Scale = nextScale;

                for (int m = 0; m < modes.Length; m++)
                {
                    fastMulti.Calc.InvalidatePlacementTransform();
                    fullMulti.Calc.InvalidatePlacementCache();
                    AssertPlacementEqual(fastMulti.Calc, fullMulti.Calc, modes[m], camPos);

                    fastSingle.Calc.InvalidatePlacementTransform();
                    fullSingle.Calc.InvalidatePlacementCache();
                    AssertPlacementEqual(fastSingle.Calc, fullSingle.Calc, modes[m], camPos);
                }
            }
        }
        finally
        {
            EvilHopHostLookups.Clear(fastMulti.SoundHost);
            EvilHopHostLookups.Clear(fullMulti.SoundHost);
        }
    }
}
