using System.Runtime.CompilerServices;
using System.Runtime.InteropServices;
using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using IndustrialPark;
using IndustrialPark.Assets;
using IndustrialPark.Rendering.RenderData;
using RenderWareFile;
using RenderWareFile.Sections;
using SharpDX;
using SharpDX.Direct3D11;
using Xunit;
using IndustrialPark.Rendering;

namespace IndustrialParkTest.Rendering
{
    public class RenderDataLayoutTests
    {
        private static int ByteOffset<TStruct, TField>(ref TStruct container, ref TField field)
            where TStruct : unmanaged
            where TField : unmanaged =>
            (int)Unsafe.ByteOffset(ref Unsafe.As<TStruct, byte>(ref container), ref Unsafe.As<TField, byte>(ref field));

        private static int ReadInt32At<TStruct>(ref TStruct value, int offset) where TStruct : unmanaged =>
            MemoryMarshal.Read<int>(MemoryMarshal.AsBytes(MemoryMarshal.CreateReadOnlySpan(ref value, 1)).Slice(offset, sizeof(int)));

        [Fact]
        public void ConstantBufferRenderDataSizes_AreMultiplesOfSixteen()
        {
            Assert.Equal(0, Unsafe.SizeOf<Matrix>() % 16);
            Assert.Equal(0, Unsafe.SizeOf<DefaultRenderData>() % 16);
            Assert.Equal(0, Unsafe.SizeOf<UvAnimRenderData>() % 16);
            Assert.Equal(0, Unsafe.SizeOf<OutlineRenderData>() % 16);
            Assert.Equal(0, Unsafe.SizeOf<JspRenderData>() % 16);
            Assert.Equal(0, Unsafe.SizeOf<FogLightRenderData>() % 16);
            Assert.Equal(0, Unsafe.SizeOf<FrameRenderData>() % 16);
            Assert.Equal(0, Unsafe.SizeOf<FogLightObjectRenderData>() % 16);
            Assert.Equal(0, Unsafe.SizeOf<FogLightSubsetRenderData>() % 16);
            Assert.Equal(0, Unsafe.SizeOf<JspObjectRenderData>() % 16);
            Assert.Equal(0, Unsafe.SizeOf<JspSubsetRenderData>() % 16);
        }

        [Fact]
        public void TieredRenderDataLayouts_MatchExpectedShaderSizesAndOffsets()
        {
            Assert.Equal(0x130, Unsafe.SizeOf<FrameRenderData>());
            Assert.Equal(0x90, Unsafe.SizeOf<FogLightObjectRenderData>());
            Assert.Equal(0x40, Unsafe.SizeOf<FogLightSubsetRenderData>());
            Assert.Equal(0x40, Unsafe.SizeOf<JspObjectRenderData>());
            Assert.Equal(0x30, Unsafe.SizeOf<JspSubsetRenderData>());

            FrameRenderData frame = default;
            Assert.Equal(0x00, ByteOffset(ref frame, ref frame.FogColor));
            Assert.Equal(0x10, ByteOffset(ref frame, ref frame.FogStart));
            Assert.Equal(0x14, ByteOffset(ref frame, ref frame.FogEnd));
            Assert.Equal(0x1C, ByteOffset(ref frame, ref frame.DirectionalLightCount));
            Assert.Equal(0x20, ByteOffset(ref frame, ref frame.DirectionalLights));
            Assert.Equal(0x120, ByteOffset(ref frame, ref frame.AmbientColor));
            frame.FogEnable = true;
            Assert.Equal(1, ReadInt32At(ref frame, 0x18));
            frame.FogEnable = false;
            Assert.Equal(0, ReadInt32At(ref frame, 0x18));

            FogLightObjectRenderData fogObj = default;
            Assert.Equal(0x00, ByteOffset(ref fogObj, ref fogObj.worldViewProjection));
            Assert.Equal(0x40, ByteOffset(ref fogObj, ref fogObj.world));
            Assert.Equal(0x80, ByteOffset(ref fogObj, ref fogObj.UvAnimOffset));

            FogLightSubsetRenderData fogSub = default;
            Assert.Equal(0x00, ByteOffset(ref fogSub, ref fogSub.MaterialColor));
            Assert.Equal(0x10, ByteOffset(ref fogSub, ref fogSub.SelectedObjectColor));
            Assert.Equal(0x20, ByteOffset(ref fogSub, ref fogSub.DiffuseMult));
            Assert.Equal(0x24, ByteOffset(ref fogSub, ref fogSub.AmbientMult));
            Assert.Equal(0x28, ByteOffset(ref fogSub, ref fogSub.AlphaDiscard));
            fogSub.VertexColorEnable = true;
            fogSub.LightingEnable = true;
            fogSub.IgnoreFog = true;
            Assert.Equal(1, ReadInt32At(ref fogSub, 0x2C));
            Assert.Equal(1, ReadInt32At(ref fogSub, 0x30));
            Assert.Equal(1, ReadInt32At(ref fogSub, 0x34));
            fogSub.IgnoreFog = false;
            Assert.Equal(0, ReadInt32At(ref fogSub, 0x34));

            JspObjectRenderData jspObj = default;
            Assert.Equal(0x00, ByteOffset(ref jspObj, ref jspObj.worldViewProjection));

            JspSubsetRenderData jspSub = default;
            Assert.Equal(0x00, ByteOffset(ref jspSub, ref jspSub.MaterialColor));
            Assert.Equal(0x10, ByteOffset(ref jspSub, ref jspSub.SelectedObjectColor));
            Assert.Equal(0x20, ByteOffset(ref jspSub, ref jspSub.AlphaDiscard));
            jspSub.VertexColorEnable = true;
            jspSub.LightmapEnable = true;
            Assert.Equal(1, ReadInt32At(ref jspSub, 0x24));
            Assert.Equal(1, ReadInt32At(ref jspSub, 0x28));
            jspSub.LightmapEnable = false;
            Assert.Equal(0, ReadInt32At(ref jspSub, 0x28));

            FogLightSubsetRenderData fogSubCopy = fogSub;
            Assert.True(fogSub.Equals(fogSubCopy));
            fogSubCopy.IgnoreFog = true;
            Assert.False(fogSub.Equals(fogSubCopy));

            JspSubsetRenderData jspSubCopy = jspSub;
            Assert.True(jspSub.Equals(jspSubCopy));
            jspSubCopy.AlphaDiscard = 0.5f;
            Assert.False(jspSub.Equals(jspSubCopy));
        }

        [Fact]
        public void ConstantBufferDescription_UsesDynamicWriteDiscardLayout()
        {
            BufferDescription desc = ConstantBuffer<FogLightSubsetRenderData>.CreateBufferDescription(Unsafe.SizeOf<FogLightSubsetRenderData>());
            Assert.Equal(ResourceUsage.Dynamic, desc.Usage);
            Assert.Equal(BindFlags.ConstantBuffer, desc.BindFlags);
            Assert.Equal(CpuAccessFlags.Write, desc.CpuAccessFlags);
            Assert.Equal(0x40, desc.SizeInBytes);

            BufferDescription unaligned = ConstantBuffer<int>.CreateBufferDescription(4);
            Assert.Equal(16, unaligned.SizeInBytes);
        }

        [Fact]
        public void ExplicitRenderDataLayouts_MatchExpectedShaderSizes()
        {
            Assert.Equal(0x90, Unsafe.SizeOf<JspRenderData>());
            Assert.Equal(0x210, Unsafe.SizeOf<FogLightRenderData>());
            Assert.Equal(0x20, Unsafe.SizeOf<DirectionalLight>());
            Assert.Equal(0x100, Unsafe.SizeOf<DirectionalLightArray>());

            JspRenderData jsp = default;
            Assert.Equal(0x00, ByteOffset(ref jsp, ref jsp.worldViewProjection));
            Assert.Equal(0x40, ByteOffset(ref jsp, ref jsp.MaterialColor));
            Assert.Equal(0x50, ByteOffset(ref jsp, ref jsp.FogColor));
            Assert.Equal(0x60, ByteOffset(ref jsp, ref jsp.FogStart));
            Assert.Equal(0x64, ByteOffset(ref jsp, ref jsp.FogEnd));
            Assert.Equal(0x70, ByteOffset(ref jsp, ref jsp.SelectedObjectColor));
            Assert.Equal(0x80, ByteOffset(ref jsp, ref jsp.AlphaDiscard));

            jsp.FogEnable = true;
            jsp.VertexColorEnable = true;
            jsp.LightmapEnable = true;
            Assert.Equal(1, ReadInt32At(ref jsp, 0x68));
            Assert.Equal(1, ReadInt32At(ref jsp, 0x6C));
            Assert.Equal(1, ReadInt32At(ref jsp, 0x84));
            jsp.LightmapEnable = false;
            Assert.Equal(0, ReadInt32At(ref jsp, 0x84));

            FogLightRenderData fogLight = default;
            Assert.Equal(0x00, ByteOffset(ref fogLight, ref fogLight.worldViewProjection));
            Assert.Equal(0x40, ByteOffset(ref fogLight, ref fogLight.world));
            Assert.Equal(0x80, ByteOffset(ref fogLight, ref fogLight.ColorMultiplier));
            Assert.Equal(0x90, ByteOffset(ref fogLight, ref fogLight.MaterialColor));
            Assert.Equal(0xA0, ByteOffset(ref fogLight, ref fogLight.UvAnimOffset));
            Assert.Equal(0xB0, ByteOffset(ref fogLight, ref fogLight.FogColor));
            Assert.Equal(0xC0, ByteOffset(ref fogLight, ref fogLight.FogStart));
            Assert.Equal(0xC4, ByteOffset(ref fogLight, ref fogLight.FogEnd));
            Assert.Equal(0xD0, ByteOffset(ref fogLight, ref fogLight.DirectionalLights));
            Assert.Equal(0x1D0, ByteOffset(ref fogLight, ref fogLight.AmbientColor));
            Assert.Equal(0x1E4, ByteOffset(ref fogLight, ref fogLight.DiffuseMult));
            Assert.Equal(0x1E8, ByteOffset(ref fogLight, ref fogLight.AmbientMult));
            Assert.Equal(0x1EC, ByteOffset(ref fogLight, ref fogLight.DirectionalLightCount));
            Assert.Equal(0x1F0, ByteOffset(ref fogLight, ref fogLight.SelectedObjectColor));
            Assert.Equal(0x200, ByteOffset(ref fogLight, ref fogLight.AlphaDiscard));

            fogLight.FogEnable = true;
            fogLight.VertexColorEnable = true;
            fogLight.LightingEnable = true;
            fogLight.DirectionalLightCount = 3;
            Assert.Equal(1, ReadInt32At(ref fogLight, 0xC8));
            Assert.Equal(1, ReadInt32At(ref fogLight, 0xCC));
            Assert.Equal(1, ReadInt32At(ref fogLight, 0x1E0));
            Assert.Equal(3, ReadInt32At(ref fogLight, 0x1EC));
            fogLight.LightingEnable = false;
            Assert.Equal(0, ReadInt32At(ref fogLight, 0x1E0));
        }

        [Fact]
        public void FrameLightingData_NormalizesDirectionalLightsAndSkipsZeroVectors()
        {
            var lkit = new EvilHop.Assets.LightKitAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("test_lkit")),
                Name = "test_lkit",
                Lights =
                {
                    new EvilHop.Assets.LightKitAsset.Light { Type = EvilHop.Assets.LightKitAsset.Light.Shape.Ambient, Color = new EvilHop.Primitives.Rgba(0.2f, 0.4f, 0.6f, 0.5f) },
                    new EvilHop.Assets.LightKitAsset.Light { Type = EvilHop.Assets.LightKitAsset.Light.Shape.Directional, At = System.Numerics.Vector3.Zero, Color = new EvilHop.Primitives.Rgba(1f, 1f, 1f, 1f) },
                    new EvilHop.Assets.LightKitAsset.Light { Type = EvilHop.Assets.LightKitAsset.Light.Shape.Directional, At = new System.Numerics.Vector3(3f, 4f, 0f), Color = new EvilHop.Primitives.Rgba(0.5f, 0.25f, 0.75f, 1f) }
                }
            };

            var state = EvilHopLkitSceneDescriptor.CreateState(lkit.Id.Value, lkit);
            var snapshot = FrameLightingData.Create(null, false, state, false);

            Assert.False(snapshot.FogEnable);
            Assert.True(snapshot.HasSceneLightKit);
            Assert.True(snapshot.LightingAllowed);
            Assert.Equal(1, snapshot.DirectionalLightCount);
            Assert.Equal(0.6f, snapshot.DirectionalLights[0].Direction.X, 4);
            Assert.Equal(0.8f, snapshot.DirectionalLights[0].Direction.Y, 4);
            Assert.Equal(0f, snapshot.DirectionalLights[0].Direction.Z, 4);
            Assert.Equal(0.1f, snapshot.AmbientColor.X, 4);
            Assert.Equal(0.2f, snapshot.AmbientColor.Y, 4);
            Assert.Equal(0.3f, snapshot.AmbientColor.Z, 4);
            Assert.Equal(1f, snapshot.AmbientColor.W, 4);

            FogLightRenderData renderData = default;
            snapshot.ApplyTo(ref renderData);
            Assert.Equal(1, renderData.DirectionalLightCount);
            Assert.Equal(snapshot.DirectionalLights[0].Direction, renderData.DirectionalLights[0].Direction);
            Assert.Equal(snapshot.AmbientColor, renderData.AmbientColor);

            FrameRenderData frameData = snapshot.ToFrameRenderData();
            Assert.Equal(snapshot.FogEnable, frameData.FogEnable);
            Assert.Equal(snapshot.DirectionalLightCount, frameData.DirectionalLightCount);
            Assert.Equal(snapshot.DirectionalLights[0].Direction, frameData.DirectionalLights[0].Direction);
            Assert.Equal(snapshot.AmbientColor, frameData.AmbientColor);

            var disabledSnapshot = FrameLightingData.Create(null, true, state, true);
            Assert.False(disabledSnapshot.FogEnable);
            Assert.True(disabledSnapshot.HasSceneLightKit);
            Assert.False(disabledSnapshot.LightingAllowed);
        }

        [Fact]
        public void FrameLightingData_CapsDirectionalLightsAtMax()
        {
            var lkit = new EvilHop.Assets.LightKitAsset
            {
                Id = new EvilHop.Common.AssetId(BKDRHash.Calculate("test_lkit_max")),
                Name = "test_lkit_max"
            };
            for (int i = 0; i < FogLightRenderData.MAX_DIRECTIONAL_LIGHTS + 3; i++)
                lkit.Lights.Add(new EvilHop.Assets.LightKitAsset.Light { Type = EvilHop.Assets.LightKitAsset.Light.Shape.Directional, At = new System.Numerics.Vector3(0f, 0f, i + 1f), Color = new EvilHop.Primitives.Rgba(1f, 1f, 1f, 1f) });

            var snapshot = FrameLightingData.Create(null, false, EvilHopLkitSceneDescriptor.CreateState(lkit.Id.Value, lkit), false);

            Assert.Equal(FogLightRenderData.MAX_DIRECTIONAL_LIGHTS, snapshot.DirectionalLightCount);
            for (int i = 0; i < FogLightRenderData.MAX_DIRECTIONAL_LIGHTS; i++)
                Assert.Equal(1f, snapshot.DirectionalLights[i].Direction.Z, 4);
        }

        [Theory]
        [InlineData(0f, 0f)]
        [InlineData(100f, 100f)]
        [InlineData(-25f, -25f)]
        [InlineData(200f, 100f)]
        [InlineData(0f, -10f)]
        [InlineData(-10f, -50f)]
        [InlineData(float.NaN, 100f)]
        [InlineData(10f, float.NaN)]
        [InlineData(float.NaN, float.NaN)]
        [InlineData(float.NegativeInfinity, 100f)]
        [InlineData(10f, float.PositiveInfinity)]
        [InlineData(float.NegativeInfinity, float.PositiveInfinity)]
        [InlineData(float.PositiveInfinity, float.PositiveInfinity)]
        [InlineData(-float.MaxValue, float.MaxValue)]
        public void FrameLightingData_DisablesFogAndZeroesDistances_WhenSpanIsInvalidOrNonFinite(float fogStart, float fogEnd)
        {
            var fogColor = new Vector4(0.25f, 0.5f, 0.75f, 1f);
            var fog = new SceneFogState(0x1001u, fogColor, Vector4.Zero, fogStart, fogEnd);

            var snapshot = FrameLightingData.Create(fog, fogDontRender: false, sceneLightKit: null, lightKitDontRender: false);

            Assert.False(snapshot.FogEnable);
            Assert.Equal(0f, snapshot.FogStart);
            Assert.Equal(0f, snapshot.FogEnd);
            Assert.Equal(fogColor, snapshot.FogColor);

            FogLightRenderData renderData = default;
            snapshot.ApplyTo(ref renderData);
            Assert.False(renderData.FogEnable);
            Assert.Equal(0f, renderData.FogStart);
            Assert.Equal(0f, renderData.FogEnd);
            Assert.Equal(fogColor, renderData.FogColor);

            FrameRenderData frameData = snapshot.ToFrameRenderData();
            Assert.False(frameData.FogEnable);
            Assert.Equal(0f, frameData.FogStart);
            Assert.Equal(0f, frameData.FogEnd);
            Assert.Equal(fogColor, frameData.FogColor);
        }

        [Fact]
        public void FrameLightingData_DisablesFogAndZeroesDistances_WhenFogIsHidden()
        {
            var fogColor = new Vector4(0.1f, 0.2f, 0.3f, 1f);
            var validFog = new SceneFogState(0x1002u, fogColor, Vector4.Zero, 10f, 500f);

            var snapshot = FrameLightingData.Create(validFog, fogDontRender: true, sceneLightKit: null, lightKitDontRender: false);

            Assert.False(snapshot.FogEnable);
            Assert.Equal(0f, snapshot.FogStart);
            Assert.Equal(0f, snapshot.FogEnd);
            Assert.Equal(fogColor, snapshot.FogColor);

            FogLightRenderData renderData = default;
            snapshot.ApplyTo(ref renderData);
            Assert.False(renderData.FogEnable);
            Assert.Equal(0f, renderData.FogStart);
            Assert.Equal(0f, renderData.FogEnd);

            FrameRenderData frameData = snapshot.ToFrameRenderData();
            Assert.False(frameData.FogEnable);
            Assert.Equal(0f, frameData.FogStart);
            Assert.Equal(0f, frameData.FogEnd);
        }

        [Theory]
        [InlineData(10f, 500f)]
        [InlineData(0f, 250f)]
        [InlineData(-50f, 100f)]
        [InlineData(-100f, -10f)]
        public void FrameLightingData_EnablesFogAndPreservesDistances_WhenSpanIsPositiveAndFinite(float fogStart, float fogEnd)
        {
            var fogColor = new Vector4(0.4f, 0.6f, 0.8f, 1f);
            var fog = new SceneFogState(0x1003u, fogColor, Vector4.Zero, fogStart, fogEnd);

            var snapshot = FrameLightingData.Create(fog, fogDontRender: false, sceneLightKit: null, lightKitDontRender: false);

            Assert.True(snapshot.FogEnable);
            Assert.Equal(fogStart, snapshot.FogStart);
            Assert.Equal(fogEnd, snapshot.FogEnd);
            Assert.Equal(fogColor, snapshot.FogColor);

            FogLightRenderData renderData = default;
            snapshot.ApplyTo(ref renderData);
            Assert.True(renderData.FogEnable);
            Assert.Equal(fogStart, renderData.FogStart);
            Assert.Equal(fogEnd, renderData.FogEnd);
            Assert.Equal(fogColor, renderData.FogColor);

            FrameRenderData frameData = snapshot.ToFrameRenderData();
            Assert.True(frameData.FogEnable);
            Assert.Equal(fogStart, frameData.FogStart);
            Assert.Equal(fogEnd, frameData.FogEnd);
            Assert.Equal(fogColor, frameData.FogColor);
        }

        [Fact]
        public void RenderWareVertexLayout_PreservesNormalAndAddsSecondUv()
        {
            Assert.Equal(28, Marshal.SizeOf<VertexColoredTextured>());
            Assert.Equal(0, Marshal.OffsetOf<VertexColoredTextured>(nameof(VertexColoredTextured.Position)).ToInt32());
            Assert.Equal(16, Marshal.OffsetOf<VertexColoredTextured>(nameof(VertexColoredTextured.Color)).ToInt32());
            Assert.Equal(20, Marshal.OffsetOf<VertexColoredTextured>(nameof(VertexColoredTextured.TextureCoordinate)).ToInt32());

            Assert.Equal(48, Marshal.SizeOf<VertexColoredTexturedNormalized>());
            Assert.Equal(0, Marshal.OffsetOf<VertexColoredTexturedNormalized>(nameof(VertexColoredTexturedNormalized.Position)).ToInt32());
            Assert.Equal(16, Marshal.OffsetOf<VertexColoredTexturedNormalized>(nameof(VertexColoredTexturedNormalized.Color)).ToInt32());
            Assert.Equal(20, Marshal.OffsetOf<VertexColoredTexturedNormalized>(nameof(VertexColoredTexturedNormalized.TextureCoordinate)).ToInt32());
            Assert.Equal(28, Marshal.OffsetOf<VertexColoredTexturedNormalized>(nameof(VertexColoredTexturedNormalized.Normal)).ToInt32());
            Assert.Equal(40, Marshal.OffsetOf<VertexColoredTexturedNormalized>(nameof(VertexColoredTexturedNormalized.TextureCoordinate2)).ToInt32());
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void JspLightmap_UsesDualTextureInEitherEffectSlot(bool secondSlot)
        {
            var dual = new MaterialEffectDualTextures();
            dual.Texture.DiffuseTextureName = "lightmap";
            var effect = new MaterialEffectsPLG_0120 { value = MaterialEffectType.DualTextures };
            if (secondSlot)
                effect.materialEffect2 = dual;
            else
                effect.materialEffect1 = dual;
            var material = new Material_0007(new MaterialStruct_0001(), null, new Extension_0003(new RWSection[] { effect }));

            Assert.Equal("lightmap", RenderWareModelFile.GetJspLightmapName(material, true));
            Assert.Null(RenderWareModelFile.GetJspLightmapName(material, false));
            dual.Texture = null;
            Assert.Null(RenderWareModelFile.GetJspLightmapName(material, true));
        }

        [Fact]
        public void JspLightmap_IgnoresOtherMaterialEffects()
        {
            var effect = new MaterialEffectsPLG_0120 { MaterialEffectType = MaterialEffectType.DualTexturesUvTransformation };
            ((MaterialEffectDualTextures)effect.materialEffect1).Texture.DiffuseTextureName = "not-a-lightmap";
            var material = new Material_0007(new MaterialStruct_0001(), null, new Extension_0003(new RWSection[] { effect }));

            Assert.Null(RenderWareModelFile.GetJspLightmapName(material, true));
            Assert.Null(RenderWareModelFile.GetJspLightmapName(null, true));
        }

        [Theory]
        [InlineData(MaterialEffectType.DualTextures, false)]
        [InlineData(MaterialEffectType.DualTextures, true)]
        [InlineData(MaterialEffectType.DualTexturesUvTransformation, false)]
        [InlineData(MaterialEffectType.DualTexturesUvTransformation, true)]
        public void DualTextureEffect_DetectsBothSlotsAndCombinedUvEffects(MaterialEffectType type, bool secondSlot)
        {
            var dual = new MaterialEffectDualTextures
            {
                SourceBlendMode = RenderWareFile.Sections.BlendFactorType.SourceAlpha,
                DestBlendMode = RenderWareFile.Sections.BlendFactorType.InverseSourceAlpha
            };
            dual.Texture.DiffuseTextureName = "detail";
            var effect = new MaterialEffectsPLG_0120 { value = type };
            if (secondSlot)
                effect.materialEffect2 = dual;
            else
                effect.materialEffect1 = dual;
            var material = new Material_0007(new MaterialStruct_0001(), null, new Extension_0003(new RWSection[] { effect }));

            var (modelEffect, jspEffect) = RenderWareModelFile.GetDualTextureEffects(material);
            Assert.Same(dual, modelEffect);
            Assert.Equal(type == MaterialEffectType.DualTextures ? null : dual, jspEffect);
            dual.Texture = null;
            Assert.Equal((null, null), RenderWareModelFile.GetDualTextureEffects(material));
        }

        [Theory]
        [InlineData(false)]
        [InlineData(true)]
        public void DualTextureEffect_KeepsJspLightmapsSeparateFromCombinedEffects(bool combinedFirst)
        {
            var lightmap = new MaterialEffectDualTextures
            {
                SourceBlendMode = RenderWareFile.Sections.BlendFactorType.One,
                DestBlendMode = RenderWareFile.Sections.BlendFactorType.Zero
            };
            lightmap.Texture.DiffuseTextureName = "lightmap";
            var detail = new MaterialEffectDualTextures
            {
                SourceBlendMode = RenderWareFile.Sections.BlendFactorType.SourceAlpha,
                DestBlendMode = RenderWareFile.Sections.BlendFactorType.InverseSourceAlpha
            };
            detail.Texture.DiffuseTextureName = "detail";
            var lightmapEffect = new MaterialEffectsPLG_0120 { value = MaterialEffectType.DualTextures, materialEffect1 = lightmap };
            var detailEffect = new MaterialEffectsPLG_0120 { value = MaterialEffectType.DualTexturesUvTransformation, materialEffect1 = detail };
            RWSection[] effects = combinedFirst ? [detailEffect, lightmapEffect] : [lightmapEffect, detailEffect];
            var material = new Material_0007(new MaterialStruct_0001(), null, new Extension_0003(effects));

            var (modelEffect, jspEffect) = RenderWareModelFile.GetDualTextureEffects(material);
            Assert.Same(combinedFirst ? detail : lightmap, modelEffect);
            Assert.Same(detail, jspEffect);
        }

        [Fact]
        public void DualTextureEffect_RejectsInvalidBlendFactors()
        {
            var effect = new MaterialEffectsPLG_0120 { MaterialEffectType = MaterialEffectType.DualTextures };
            var dual = (MaterialEffectDualTextures)effect.materialEffect1;
            dual.Texture.DiffuseTextureName = "detail";
            var material = new Material_0007(new MaterialStruct_0001(), null, new Extension_0003(new RWSection[] { effect }));
            Assert.Equal((null, null), RenderWareModelFile.GetDualTextureEffects(material));
            dual.SourceBlendMode = RenderWareFile.Sections.BlendFactorType.One;
            dual.DestBlendMode = RenderWareFile.Sections.BlendFactorType.SourceAlphaSaturated;
            Assert.Equal((null, null), RenderWareModelFile.GetDualTextureEffects(material));
        }

        [Theory]
        [InlineData(0x0000, 0)]
        [InlineData(0x4000, 100)]
        [InlineData(0x8000, 150)]
        [InlineData(0xC000, 200)]
        [InlineData(0xC002, 0)]
        public void RatProtoJspAlphaDiscard_FollowsNodeFlags(int flags, int expected)
        {
            var node = new xJSPNodeInfo { nodeFlags = (ushort)flags };
            Assert.Equal(expected, node.AlphaDiscard);
        }

        [Fact]
        public void JspNodes_AreOrderedAcrossAssetsBySortOrderThenDepthWrite()
        {
            var nodes = new[]
            {
                new xJSPNodeInfo { sortOrder = 2 },
                new xJSPNodeInfo { sortOrder = 0, nodeFlags = 2 },
                new xJSPNodeInfo { sortOrder = 1 },
                new xJSPNodeInfo { sortOrder = 0 },
                new xJSPNodeInfo { sortOrder = 2, nodeFlags = 2 }
            };
            var entries = Enumerable.Range(0, nodes.Length)
                .Select(i => (Asset: (AssetJSP)null, AtomicIndex: i, NodeInfos: nodes));

            Assert.Equal(new[] { 3, 1, 2, 0, 4 },
                SharpRenderer.OrderJspNodes(entries).Select(n => n.AtomicIndex));
        }

        [Theory]
        [InlineData("VS", "vs_5_0")]
        [InlineData("PS", "ps_5_0")]
        [InlineData("PS_Dual", "ps_5_0")]
        public void JspShader_CompilesUsingRuntimeCompiler(string entryPoint, string profile)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Resources", "SharpDX", "Shader_JSP.hlsl");
            using var shader = SharpDX.D3DCompiler.ShaderBytecode.CompileFromFile(path, entryPoint, profile);
            Assert.NotNull(shader.Bytecode);
        }

        [Theory]
        [InlineData("VS", "vs_5_0")]
        [InlineData("PS", "ps_5_0")]
        [InlineData("VS_Dual", "vs_5_0")]
        [InlineData("PS_Dual", "ps_5_0")]
        public void FogLightShader_CompilesUsingRuntimeCompiler(string entryPoint, string profile)
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Resources", "SharpDX", "Shader_FogLight.hlsl");
            using var shader = SharpDX.D3DCompiler.ShaderBytecode.CompileFromFile(path, entryPoint, profile);
            Assert.NotNull(shader.Bytecode);
        }

        [Fact]
        public void FogLightShader_EnforcesGuardedAlphaDiscardInBaseAndDualPixelShaders()
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Resources", "SharpDX", "Shader_FogLight.hlsl");
            string source = File.ReadAllText(path);

            // Strip comments so commented-out discard checks cannot satisfy the contract.
            string stripped = Regex.Replace(source, @"//[^\r\n]*|/\*[\s\S]*?\*/", string.Empty);

            string shouldDiscardBody = ExtractFunctionBody(stripped, "ShouldDiscard");
            Assert.Contains("dot(color, color) == 0", shouldDiscardBody);
            Assert.Contains("AlphaDiscard > 0.0", shouldDiscardBody);
            Assert.Contains("!(color.a > AlphaDiscard)", shouldDiscardBody);

            string finishPsBody = ExtractFunctionBody(stripped, "FinishPS");
            int finishDiscardIndex = finishPsBody.IndexOf("ShouldDiscard(finalColor)", StringComparison.Ordinal);
            int finishFogIndex = finishPsBody.IndexOf("FogEnable && !IgnoreFog", StringComparison.Ordinal);
            Assert.True(finishDiscardIndex >= 0, "FinishPS must check ShouldDiscard(finalColor).");
            Assert.Contains("discard;", finishPsBody);
            Assert.True(finishFogIndex > finishDiscardIndex, "FinishPS must discard before fog blending.");

            string psDualBody = ExtractFunctionBody(stripped, "PS_Dual");
            int dualDiscardIndex = psDualBody.IndexOf("ShouldDiscard(baseColor)", StringComparison.Ordinal);
            int dualSampleIndex = psDualBody.IndexOf("dualTexture.Sample", StringComparison.Ordinal);
            Assert.True(dualDiscardIndex >= 0, "PS_Dual must check ShouldDiscard(baseColor).");
            Assert.Contains("discard;", psDualBody);
            Assert.True(dualSampleIndex > dualDiscardIndex, "PS_Dual must discard before sampling dualTexture.");
        }

        private static string ExtractFunctionBody(string source, string functionName)
        {
            var match = Regex.Match(source, $@"\b{Regex.Escape(functionName)}\s*\([^)]*\)[^{{]*\{{");
            Assert.True(match.Success, $"Could not find function '{functionName}' in Shader_FogLight.hlsl.");

            int bodyStart = match.Index + match.Length;
            int depth = 1;
            for (int i = bodyStart; i < source.Length; i++)
            {
                if (source[i] == '{')
                    depth++;
                else if (source[i] == '}')
                {
                    depth--;
                    if (depth == 0)
                        return source.Substring(bodyStart, i - bodyStart);
                }
            }

            throw new Xunit.Sdk.XunitException($"Unterminated function body for '{functionName}'.");
        }
    }
}
