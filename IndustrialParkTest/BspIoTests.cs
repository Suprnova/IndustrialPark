using IndustrialPark.Models;
using RenderWareFile;
using RenderWareFile.Sections;
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.CompilerServices;
using System.Threading;
using Xunit;

namespace IndustrialParkTest;

public class BspIoTests
{
    private static readonly PropertyInfo IsNativeDataProperty =
        typeof(AtomicSectorStruct_0001).GetProperty(nameof(AtomicSectorStruct_0001.isNativeData))!;

    private static readonly PropertyInfo SectionIdentifierProperty =
        typeof(RWSection).GetProperty(nameof(RWSection.sectionIdentifier))!;

    private static Material_0007 CreateMaterial(string textureName)
    {
        if (textureName == null)
        {
            return new Material_0007(
                new MaterialStruct_0001 { isTextured = 0 },
                null,
                new Extension_0003(Array.Empty<RWSection>()));
        }

        return new Material_0007(
            new MaterialStruct_0001 { isTextured = 1 },
            new Texture_0006 { DiffuseTextureName = textureName },
            new Extension_0003(Array.Empty<RWSection>()));
    }

    private static World_000B CreateWorld(RWSection firstWorldChunk, params Material_0007[] materials)
    {
        var materialList = (MaterialList_0008)RuntimeHelpers.GetUninitializedObject(typeof(MaterialList_0008));
        materialList.materialList = materials;

        return new World_000B
        {
            worldStruct = new WorldStruct_0001(),
            materialList = materialList,
            firstWorldChunk = firstWorldChunk,
            worldExtension = new Extension_0003(Array.Empty<RWSection>())
        };
    }

    private static AtomicSector_0009 CreateNonNativeAtomicSector(
        Vertex3[] vertices,
        Vertex2[] uvs,
        Color[] colors,
        RenderWareFile.Triangle[] triangles)
    {
        var sector = new AtomicSector_0009
        {
            atomicSectorStruct = new AtomicSectorStruct_0001
            {
                vertexArray = vertices,
                uvArray = uvs,
                colorArray = colors,
                triangleArray = triangles
            },
            atomicSectorExtension = new Extension_0003(Array.Empty<RWSection>())
        };
        SectionIdentifierProperty.SetValue(sector, Section.AtomicSector);
        return sector;
    }

    private static AtomicSector_0009 CreateNativeAtomicSector(params RWSection[] extensionSections)
    {
        var sectorStruct = new AtomicSectorStruct_0001();
        IsNativeDataProperty.SetValue(sectorStruct, true);

        var sector = new AtomicSector_0009
        {
            atomicSectorStruct = sectorStruct,
            atomicSectorExtension = new Extension_0003(extensionSections)
        };
        SectionIdentifierProperty.SetValue(sector, Section.AtomicSector);
        return sector;
    }

    private static PlaneSector_000A CreatePlaneSector(RWSection left, RWSection right)
    {
        var plane = (PlaneSector_000A)RuntimeHelpers.GetUninitializedObject(typeof(PlaneSector_000A));
        SectionIdentifierProperty.SetValue(plane, Section.PlaneSector);
        plane.leftSection = left;
        plane.rightSection = right;
        return plane;
    }

    private static NativeDataPLG_0510 CreateNativeDataPlg(NativeDataGC nativeData)
    {
        var nativeStruct = (NativeDataStruct_0001)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataStruct_0001));
        nativeStruct.nativeDataType = NativeDataType.GameCube;
        nativeStruct.nativeData = nativeData;

        var nativePlg = (NativeDataPLG_0510)RuntimeHelpers.GetUninitializedObject(typeof(NativeDataPLG_0510));
        nativePlg.nativeDataStruct = nativeStruct;
        return nativePlg;
    }

    private static NativeDataGC CreateMultiDisplayListNativeData()
    {
        return new NativeDataGC
        {
            attr =
            [
                new VertexAttribute<Vertex3>(
                    [
                        new Vertex3(0f, 0f, 0f),
                        new Vertex3(1f, 0f, 0f),
                        new Vertex3(0f, 1f, 0f),
                        new Vertex3(1f, 1f, 0f),
                        new Vertex3(2f, 0f, 0f),
                        new Vertex3(3f, 0f, 0f),
                        new Vertex3(2f, 1f, 0f),
                        new Vertex3(10f, 0f, 0f),
                        new Vertex3(11f, 0f, 0f),
                        new Vertex3(10f, 1f, 0f),
                        new Vertex3(11f, 1f, 0f),
                    ],
                    rwGCNVertexAttribute.rwGCNVA_POS),
                new VertexAttribute<Vertex3>(
                    [
                        new Vertex3(0f, 0f, 1f),
                        new Vertex3(0f, 1f, 0f),
                    ],
                    rwGCNVertexAttribute.rwGCNVA_NRM),
                new VertexAttribute<Color>(
                    [
                        new Color(255, 128, 64, 255),
                        new Color(10, 20, 30, 40),
                    ],
                    rwGCNVertexAttribute.rwGCNVA_CLR0),
                new VertexAttribute<Vertex2>(
                    [
                        new Vertex2(0f, 1f),
                        new Vertex2(1f, 2f),
                    ],
                    rwGCNVertexAttribute.rwGCNVA_TEX0),
            ],
            displayList =
            [
                new TriangleDeclaration
                {
                    MaterialIndex = 0,
                    strips =
                    [
                        // Strip 1: 4 vertices -> indices 1..4, 2 triangles with alternating winding
                        new TriangleStrip
                        {
                            primitive = GXPrimitive.GX_TRIANGLESTRIP,
                            numIndices = 4,
                            indices =
                            [
                                [0, 0, 0, 0],
                                [1, 0, 0, 1],
                                [2, 0, 0, 0],
                                [3, 0, 0, 1],
                            ]
                        },
                        // Strip 2: 3 vertices -> indices 5..7, 1 triangle
                        new TriangleStrip
                        {
                            primitive = GXPrimitive.GX_TRIANGLESTRIP,
                            numIndices = 3,
                            indices =
                            [
                                [4, 0, 0, 0],
                                [5, 0, 0, 1],
                                [6, 0, 0, 0],
                            ]
                        }
                    ]
                },
                new TriangleDeclaration
                {
                    MaterialIndex = 1,
                    strips =
                    [
                        // Display list 2, Strip 1: 4 vertices -> indices 8..11, 2 triangles with alternating winding
                        new TriangleStrip
                        {
                            primitive = GXPrimitive.GX_TRIANGLESTRIP,
                            numIndices = 4,
                            indices =
                            [
                                [7, 1, 1, 1],
                                [8, 1, 1, 0],
                                [9, 1, 1, 1],
                                [10, 1, 1, 0],
                            ]
                        }
                    ]
                }
            ]
        };
    }

    private static string[] ReadLines(StringWriter writer)
    {
        return writer.ToString().Replace("\r\n", "\n").Split('\n');
    }

    [Fact]
    public void WriteBSPtoOBJ_NativeGameCube_MultipleDisplayListsAndStrips_ExportsAllGeometryWithVnNormals()
    {
        var binMesh = new BinMeshPLG_050E
        {
            numMeshes = 2,
            binMeshList =
            [
                new BinMesh { materialIndex = 0, indexCount = 7 },
                new BinMesh { materialIndex = 1, indexCount = 4 }
            ]
        };
        var sector = CreateNativeAtomicSector(binMesh, CreateNativeDataPlg(CreateMultiDisplayListNativeData()));
        var world = CreateWorld(sector, CreateMaterial("grass"), CreateMaterial("stone"));

        using var objWriter = new StringWriter();
        using var mtlWriter = new StringWriter();

        BSP_IO.WriteBSPtoOBJ(objWriter, mtlWriter, "level", "level.MTL", [world], flipUVs: true);

        string[] objLines = ReadLines(objWriter);
        string[] vertexLines = objLines.Where(l => l.StartsWith("v ", StringComparison.Ordinal)).ToArray();
        string[] normalLines = objLines.Where(l => l.StartsWith("vn ", StringComparison.Ordinal)).ToArray();
        string[] uvLines = objLines.Where(l => l.StartsWith("vt ", StringComparison.Ordinal)).ToArray();
        string[] colorLines = objLines.Where(l => l.StartsWith("vc ", StringComparison.Ordinal)).ToArray();
        string[] faceLines = objLines.Where(l => l.StartsWith("f ", StringComparison.Ordinal)).ToArray();

        Assert.Equal("# Exported by Heroes Power Plant", objLines[0]);
        Assert.Equal("mtllib level.MTL", objLines[1]);

        // 4 + 3 + 4 = 11 vertices across all 3 strips; normals must use "vn ", not "v "
        Assert.Equal(11, vertexLines.Length);
        Assert.Equal(11, normalLines.Length);
        Assert.Equal(11, uvLines.Length);
        Assert.Equal(11, colorLines.Length);

        Assert.Equal("v 0 0 0", vertexLines[0]);
        Assert.Equal("v 2 0 0", vertexLines[4]);
        Assert.Equal("v 11 1 0", vertexLines[10]);

        Assert.Equal("vn 0 0 1", normalLines[0]);
        Assert.Equal("vn 0 1 0", normalLines[7]);

        // flipUVs = true negates V
        Assert.Equal("vt 0 -1", uvLines[0]);
        Assert.Equal("vt 1 -2", uvLines[1]);

        Assert.Equal("vc 255 128 64 255", colorLines[0]);
        Assert.Equal("vc 10 20 30 40", colorLines[7]);

        // Verify all 5 triangles across all strips & display lists with alternating winding and 1-based indices
        Assert.Equal(
            [
                "f 1/1/1 2/2/2 3/3/3",
                "f 2/2/2 4/4/4 3/3/3",
                "f 5/5/5 6/6/6 7/7/7",
                "f 8/8/8 9/9/9 10/10/10",
                "f 9/9/9 11/11/11 10/10/10",
            ],
            faceLines);

        // Verify material grouping order
        int grassGroupIdx = Array.IndexOf(objLines, "g level_grass");
        int stoneGroupIdx = Array.IndexOf(objLines, "g level_stone");
        Assert.True(grassGroupIdx > 0);
        Assert.True(stoneGroupIdx > grassGroupIdx);
        Assert.Equal("usemtl grass_m", objLines[grassGroupIdx + 1]);
        Assert.Equal("f 1/1/1 2/2/2 3/3/3", objLines[grassGroupIdx + 2]);
        Assert.Equal("f 2/2/2 4/4/4 3/3/3", objLines[grassGroupIdx + 3]);
        Assert.Equal("f 5/5/5 6/6/6 7/7/7", objLines[grassGroupIdx + 4]);
        Assert.Equal("usemtl stone_m", objLines[stoneGroupIdx + 1]);
        Assert.Equal("f 8/8/8 9/9/9 10/10/10", objLines[stoneGroupIdx + 2]);
        Assert.Equal("f 9/9/9 11/11/11 10/10/10", objLines[stoneGroupIdx + 3]);

        // Verify MTL output
        string mtlText = mtlWriter.ToString();
        Assert.Contains("# Exported by Industrial Park", mtlText);
        Assert.Contains("newmtl grass_m", mtlText);
        Assert.Contains("map_Kd grass.png", mtlText);
        Assert.Contains("newmtl stone_m", mtlText);
        Assert.Contains("map_Kd stone.png", mtlText);
    }

    [Fact]
    public void WriteBSPtoOBJ_NativeGameCube_FlipUVsFalse_WritesUnflippedV()
    {
        var binMesh = new BinMeshPLG_050E
        {
            numMeshes = 1,
            binMeshList = [new BinMesh { materialIndex = 0, indexCount = 3 }]
        };
        var nativeData = new NativeDataGC
        {
            attr =
            [
                new VertexAttribute<Vertex3>(
                    [new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f)],
                    rwGCNVertexAttribute.rwGCNVA_POS),
                new VertexAttribute<Vertex2>(
                    [new Vertex2(0f, 1f), new Vertex2(1f, 2f), new Vertex2(2f, 3f)],
                    rwGCNVertexAttribute.rwGCNVA_TEX0),
            ],
            displayList =
            [
                new TriangleDeclaration
                {
                    MaterialIndex = 0,
                    strips =
                    [
                        new TriangleStrip
                        {
                            primitive = GXPrimitive.GX_TRIANGLESTRIP,
                            numIndices = 3,
                            indices = [[0, 0], [1, 1], [2, 2]]
                        }
                    ]
                }
            ]
        };

        var sector = CreateNativeAtomicSector(binMesh, CreateNativeDataPlg(nativeData));
        var world = CreateWorld(sector, CreateMaterial("tex"));

        using var objWriter = new StringWriter();
        using var mtlWriter = new StringWriter();

        BSP_IO.WriteBSPtoOBJ(objWriter, mtlWriter, "mesh", "mesh.MTL", [world], flipUVs: false);

        string[] uvLines = ReadLines(objWriter).Where(l => l.StartsWith("vt ", StringComparison.Ordinal)).ToArray();
        Assert.Equal(["vt 0 1", "vt 1 2", "vt 2 3"], uvLines);
    }

    [Fact]
    public void WriteBSPtoOBJ_NonNativeAtomicSector_ExportsVerticesUvsColorsFacesAndMtl()
    {
        var sector = CreateNonNativeAtomicSector(
            vertices:
            [
                new Vertex3(1f, 2f, 3f),
                new Vertex3(4f, 5f, 6f),
                new Vertex3(7f, 8f, 9f),
            ],
            uvs:
            [
                new Vertex2(0f, 1f),
                new Vertex2(1f, 2f),
                new Vertex2(2f, 3f),
            ],
            colors:
            [
                new Color(1, 2, 3, 4),
                new Color(5, 6, 7, 8),
                new Color(9, 10, 11, 12),
            ],
            triangles:
            [
                new RenderWareFile.Triangle(0, 0, 1, 2),
                new RenderWareFile.Triangle(1, 2, 1, 0),
            ]);

        var world = CreateWorld(sector, CreateMaterial("sand"), CreateMaterial(null));

        using var objWriter = new StringWriter();
        using var mtlWriter = new StringWriter();

        BSP_IO.WriteBSPtoOBJ(objWriter, mtlWriter, "beach", "beach.MTL", [world], flipUVs: true);

        string[] objLines = ReadLines(objWriter);
        Assert.Equal(
            ["v 1 2 3", "v 4 5 6", "v 7 8 9"],
            objLines.Where(l => l.StartsWith("v ", StringComparison.Ordinal)).ToArray());
        Assert.Equal(
            ["vt 0 -1", "vt 1 -2", "vt 2 -3"],
            objLines.Where(l => l.StartsWith("vt ", StringComparison.Ordinal)).ToArray());
        Assert.Equal(
            ["vc 1 2 3 4", "vc 5 6 7 8", "vc 9 10 11 12"],
            objLines.Where(l => l.StartsWith("vc ", StringComparison.Ordinal)).ToArray());
        Assert.Equal(
            ["f 1/1/1 2/2/2 3/3/3", "f 3/3/3 2/2/2 1/1/1"],
            objLines.Where(l => l.StartsWith("f ", StringComparison.Ordinal)).ToArray());

        Assert.Contains("g beach_sand", objLines);
        Assert.Contains("usemtl sand_m", objLines);
        Assert.Contains("g beach_default", objLines);
        Assert.Contains("usemtl default_m", objLines);

        string mtlText = mtlWriter.ToString();
        Assert.Contains("newmtl sand_m", mtlText);
        Assert.Contains("map_Kd sand.png", mtlText);
        Assert.Contains("newmtl default_m", mtlText);
        Assert.Contains("map_Kd default.png", mtlText);
    }

    [Fact]
    public void WriteBSPtoOBJ_PlaneSectorTree_TraversesNestedSectorsAndAccumulatesVertexIndices()
    {
        var sector1 = CreateNonNativeAtomicSector(
            [new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f)],
            null,
            null,
            [new RenderWareFile.Triangle(0, 0, 1, 2)]);

        var sector2 = CreateNonNativeAtomicSector(
            [new Vertex3(2f, 0f, 0f), new Vertex3(3f, 0f, 0f), new Vertex3(2f, 1f, 0f)],
            null,
            null,
            [new RenderWareFile.Triangle(0, 0, 1, 2)]);

        var sector3 = CreateNonNativeAtomicSector(
            [new Vertex3(4f, 0f, 0f), new Vertex3(5f, 0f, 0f), new Vertex3(4f, 1f, 0f)],
            null,
            null,
            [new RenderWareFile.Triangle(0, 0, 1, 2)]);

        var nestedPlane = CreatePlaneSector(sector1, sector2);
        var rootPlane = CreatePlaneSector(nestedPlane, sector3);
        var world = CreateWorld(rootPlane, CreateMaterial("floor"));

        using var objWriter = new StringWriter();
        using var mtlWriter = new StringWriter();

        BSP_IO.WriteBSPtoOBJ(objWriter, mtlWriter, "room", "room.MTL", [world], flipUVs: false);

        string[] objLines = ReadLines(objWriter);
        Assert.Equal(9, objLines.Count(l => l.StartsWith("v ", StringComparison.Ordinal)));
        Assert.Equal(
            [
                "f 1/1/1 2/2/2 3/3/3",
                "f 4/4/4 5/5/5 6/6/6",
                "f 7/7/7 8/8/8 9/9/9",
            ],
            objLines.Where(l => l.StartsWith("f ", StringComparison.Ordinal)).ToArray());
    }

    [Fact]
    public void WriteBSPtoOBJ_NativeEmptyBinMesh_ReturnsCleanlyWithoutWritingVertices()
    {
        var emptyBinMesh = new BinMeshPLG_050E
        {
            numMeshes = 0,
            binMeshList = Array.Empty<BinMesh>()
        };
        var sector = CreateNativeAtomicSector(emptyBinMesh);
        var world = CreateWorld(sector, CreateMaterial("unused"));

        using var objWriter = new StringWriter();
        using var mtlWriter = new StringWriter();

        BSP_IO.WriteBSPtoOBJ(objWriter, mtlWriter, "empty", "empty.MTL", [world], flipUVs: true);

        string[] objLines = ReadLines(objWriter);
        Assert.DoesNotContain(objLines, l => l.StartsWith("v ", StringComparison.Ordinal));
        Assert.DoesNotContain(objLines, l => l.StartsWith("vn ", StringComparison.Ordinal));
        Assert.DoesNotContain(objLines, l => l.StartsWith("f ", StringComparison.Ordinal));
        Assert.Contains("g empty_unused", objLines);
        Assert.Contains("newmtl unused_m", mtlWriter.ToString());
    }

    [Fact]
    public void WriteBSPtoOBJ_NativeMissingNativeDataPlg_ThrowsDescriptiveInvalidDataException()
    {
        var nonEmptyBinMesh = new BinMeshPLG_050E
        {
            numMeshes = 1,
            binMeshList = [new BinMesh { materialIndex = 0, indexCount = 3 }]
        };
        var sector = CreateNativeAtomicSector(nonEmptyBinMesh);
        var world = CreateWorld(sector, CreateMaterial("broken"));

        using var objWriter = new StringWriter();
        using var mtlWriter = new StringWriter();

        var ex = Assert.Throws<InvalidDataException>(() =>
            BSP_IO.WriteBSPtoOBJ(objWriter, mtlWriter, "broken", "broken.MTL", [world], flipUVs: true));

        Assert.Contains("NativeDataPLG_0510", ex.Message);
    }

    [Fact]
    public void ConvertBSPtoOBJ_WhenExportThrows_DisposesObjWriterAndClosesFileHandle()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ip_bsp_io_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string baseFile = Path.Combine(tempDir, "failing_world.obj");
            string expectedObjPath = Path.ChangeExtension(baseFile, "OBJ");
            string expectedMtlPath = Path.ChangeExtension(baseFile, "MTL");

            var nonEmptyBinMesh = new BinMeshPLG_050E
            {
                numMeshes = 1,
                binMeshList = [new BinMesh { materialIndex = 0, indexCount = 3 }]
            };
            var sector = CreateNativeAtomicSector(nonEmptyBinMesh);
            var world = CreateWorld(sector, CreateMaterial("broken"));

            Assert.Throws<InvalidDataException>(() =>
                BSP_IO.ConvertBSPtoOBJ(baseFile, [world], flipUVs: true));

            Assert.True(File.Exists(expectedObjPath));
            Assert.False(File.Exists(expectedMtlPath));

            // Exclusive open proves the StreamWriter was disposed on exception
            using (var stream = new FileStream(expectedObjPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.True(stream.CanWrite);
            }
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void ConvertBSPtoOBJ_ValidNativeWorld_WritesObjAndMtlFilesAndDisposesWriters()
    {
        string tempDir = Path.Combine(Path.GetTempPath(), "ip_bsp_io_test_" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(tempDir);
        try
        {
            string baseFile = Path.Combine(tempDir, "valid_world.obj");
            string expectedObjPath = Path.ChangeExtension(baseFile, "OBJ");
            string expectedMtlPath = Path.ChangeExtension(baseFile, "MTL");

            var binMesh = new BinMeshPLG_050E
            {
                numMeshes = 2,
                binMeshList =
                [
                    new BinMesh { materialIndex = 0, indexCount = 7 },
                    new BinMesh { materialIndex = 1, indexCount = 4 }
                ]
            };
            var sector = CreateNativeAtomicSector(binMesh, CreateNativeDataPlg(CreateMultiDisplayListNativeData()));
            var world = CreateWorld(sector, CreateMaterial("grass"), CreateMaterial("stone"));

            BSP_IO.ConvertBSPtoOBJ(baseFile, [world], flipUVs: true);

            Assert.True(File.Exists(expectedObjPath));
            Assert.True(File.Exists(expectedMtlPath));

            // Exclusive opens verify both OBJ and MTL StreamWriters were disposed
            using (var objStream = new FileStream(expectedObjPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            using (var mtlStream = new FileStream(expectedMtlPath, FileMode.Open, FileAccess.ReadWrite, FileShare.None))
            {
                Assert.True(objStream.Length > 0);
                Assert.True(mtlStream.Length > 0);
            }

            string objText = File.ReadAllText(expectedObjPath);
            string mtlText = File.ReadAllText(expectedMtlPath);
            Assert.Contains("vn 0 0 1", objText);
            Assert.Contains("f 9/9/9 11/11/11 10/10/10", objText);
            Assert.Contains("newmtl stone_m", mtlText);
        }
        finally
        {
            if (Directory.Exists(tempDir))
                Directory.Delete(tempDir, recursive: true);
        }
    }

    [Fact]
    public void WriteBSPtoOBJ_NonNativeAtomicSector_UnderCommaDecimalCulture_UsesPeriodDecimals()
    {
        var sector = CreateNonNativeAtomicSector(
            vertices:
            [
                new Vertex3(1.5f, -2.25f, 0.75f),
                new Vertex3(4.125f, 5.5f, -6.25f),
                new Vertex3(7.25f, 8.75f, 9.5f),
            ],
            uvs:
            [
                new Vertex2(0.25f, 0.75f),
                new Vertex2(0.5f, 1.25f),
                new Vertex2(0.75f, 1.5f),
            ],
            colors:
            [
                new Color(10, 20, 30, 255),
                new Color(40, 50, 60, 255),
                new Color(70, 80, 90, 255),
            ],
            triangles:
            [
                new RenderWareFile.Triangle(0, 0, 1, 2),
            ]);

        var world = CreateWorld(sector, CreateMaterial("sand"));

        CultureInfo previousCulture = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");

            using var objWriter = new StringWriter();
            using var mtlWriter = new StringWriter();
            BSP_IO.WriteBSPtoOBJ(objWriter, mtlWriter, "beach", "beach.MTL", [world], flipUVs: true);

            string[] objLines = ReadLines(objWriter);
            string[] vertexLines = objLines.Where(l => l.StartsWith("v ", StringComparison.Ordinal)).ToArray();
            string[] uvLines = objLines.Where(l => l.StartsWith("vt ", StringComparison.Ordinal)).ToArray();
            string[] colorLines = objLines.Where(l => l.StartsWith("vc ", StringComparison.Ordinal)).ToArray();
            string[] faceLines = objLines.Where(l => l.StartsWith("f ", StringComparison.Ordinal)).ToArray();

            Assert.Equal(
                ["v 1.5 -2.25 0.75", "v 4.125 5.5 -6.25", "v 7.25 8.75 9.5"],
                vertexLines);
            Assert.Equal(
                ["vt 0.25 -0.75", "vt 0.5 -1.25", "vt 0.75 -1.5"],
                uvLines);
            Assert.Equal(
                ["vc 10 20 30 255", "vc 40 50 60 255", "vc 70 80 90 255"],
                colorLines);
            Assert.Equal(["f 1/1/1 2/2/2 3/3/3"], faceLines);
            Assert.DoesNotContain(vertexLines.Concat(uvLines).Concat(colorLines).Concat(faceLines), l => l.Contains(','));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public void WriteBSPtoOBJ_NativeGameCube_UnderCommaDecimalCulture_UsesPeriodDecimals()
    {
        var binMesh = new BinMeshPLG_050E
        {
            numMeshes = 1,
            binMeshList = [new BinMesh { materialIndex = 0, indexCount = 3 }]
        };
        var nativeData = new NativeDataGC
        {
            attr =
            [
                new VertexAttribute<Vertex3>(
                    [
                        new Vertex3(1.25f, -0.5f, 3.75f),
                        new Vertex3(2.5f, 0.125f, -1.5f),
                        new Vertex3(-0.75f, 4.5f, 2.25f),
                    ],
                    rwGCNVertexAttribute.rwGCNVA_POS),
                new VertexAttribute<Vertex3>(
                    [
                        new Vertex3(0.5f, 0.25f, -0.75f),
                    ],
                    rwGCNVertexAttribute.rwGCNVA_NRM),
                new VertexAttribute<Color>(
                    [
                        new Color(128, 64, 32, 255),
                    ],
                    rwGCNVertexAttribute.rwGCNVA_CLR0),
                new VertexAttribute<Vertex2>(
                    [
                        new Vertex2(0.25f, 0.5f),
                        new Vertex2(0.75f, 1.25f),
                        new Vertex2(1.5f, 2.75f),
                    ],
                    rwGCNVertexAttribute.rwGCNVA_TEX0),
            ],
            displayList =
            [
                new TriangleDeclaration
                {
                    MaterialIndex = 0,
                    strips =
                    [
                        new TriangleStrip
                        {
                            primitive = GXPrimitive.GX_TRIANGLESTRIP,
                            numIndices = 3,
                            indices = [[0, 0, 0, 0], [1, 0, 0, 1], [2, 0, 0, 2]]
                        }
                    ]
                }
            ]
        };

        var sector = CreateNativeAtomicSector(binMesh, CreateNativeDataPlg(nativeData));
        var world = CreateWorld(sector, CreateMaterial("rock"));

        CultureInfo previousCulture = Thread.CurrentThread.CurrentCulture;
        try
        {
            Thread.CurrentThread.CurrentCulture = CultureInfo.GetCultureInfo("de-DE");

            using var objWriter = new StringWriter();
            using var mtlWriter = new StringWriter();
            BSP_IO.WriteBSPtoOBJ(objWriter, mtlWriter, "cave", "cave.MTL", [world], flipUVs: false);

            string[] objLines = ReadLines(objWriter);
            string[] vertexLines = objLines.Where(l => l.StartsWith("v ", StringComparison.Ordinal)).ToArray();
            string[] normalLines = objLines.Where(l => l.StartsWith("vn ", StringComparison.Ordinal)).ToArray();
            string[] uvLines = objLines.Where(l => l.StartsWith("vt ", StringComparison.Ordinal)).ToArray();
            string[] colorLines = objLines.Where(l => l.StartsWith("vc ", StringComparison.Ordinal)).ToArray();
            string[] faceLines = objLines.Where(l => l.StartsWith("f ", StringComparison.Ordinal)).ToArray();

            Assert.Equal(
                ["v 1.25 -0.5 3.75", "v 2.5 0.125 -1.5", "v -0.75 4.5 2.25"],
                vertexLines);
            Assert.Equal(
                ["vn 0.5 0.25 -0.75", "vn 0.5 0.25 -0.75", "vn 0.5 0.25 -0.75"],
                normalLines);
            Assert.Equal(
                ["vt 0.25 0.5", "vt 0.75 1.25", "vt 1.5 2.75"],
                uvLines);
            Assert.Equal(
                ["vc 128 64 32 255", "vc 128 64 32 255", "vc 128 64 32 255"],
                colorLines);
            Assert.Equal(["f 1/1/1 2/2/2 3/3/3"], faceLines);
            Assert.DoesNotContain(
                vertexLines.Concat(normalLines).Concat(uvLines).Concat(colorLines).Concat(faceLines),
                l => l.Contains(','));
        }
        finally
        {
            Thread.CurrentThread.CurrentCulture = previousCulture;
        }
    }

    [Fact]
    public void WriteBSPtoOBJ_MultiMaterialBucketing_PreservesOrderAndSkipsNegativeAndOutOfRangeMaterialIndices()
    {
        var binMesh = new BinMeshPLG_050E
        {
            numMeshes = 6,
            binMeshList =
            [
                new BinMesh { materialIndex = 2, indexCount = 3 },
                new BinMesh { materialIndex = 0, indexCount = 3 },
                new BinMesh { materialIndex = 0, indexCount = 3 },
                new BinMesh { materialIndex = 2, indexCount = 3 },
                new BinMesh { materialIndex = 0, indexCount = 3 },
                new BinMesh { materialIndex = 0, indexCount = 3 },
            ]
        };
        var nativeData = new NativeDataGC
        {
            attr =
            [
                new VertexAttribute<Vertex3>(
                    [
                        new Vertex3(0f, 0f, 0f),
                        new Vertex3(1f, 0f, 0f),
                        new Vertex3(0f, 1f, 0f),
                    ],
                    rwGCNVertexAttribute.rwGCNVA_POS),
            ],
            displayList =
            [
                // Vertices 1..3 -> material 2
                new TriangleDeclaration
                {
                    MaterialIndex = 2,
                    strips = [new TriangleStrip { primitive = GXPrimitive.GX_TRIANGLESTRIP, numIndices = 3, indices = [[0], [1], [2]] }]
                },
                // Vertices 4..6 -> material 0
                new TriangleDeclaration
                {
                    MaterialIndex = 0,
                    strips = [new TriangleStrip { primitive = GXPrimitive.GX_TRIANGLESTRIP, numIndices = 3, indices = [[0], [1], [2]] }]
                },
                // Vertices 7..9 -> negative materialIndex (-1), must be skipped
                new TriangleDeclaration
                {
                    MaterialIndex = -1,
                    strips = [new TriangleStrip { primitive = GXPrimitive.GX_TRIANGLESTRIP, numIndices = 3, indices = [[0], [1], [2]] }]
                },
                // Vertices 10..12 -> material 2 (second face for material 2)
                new TriangleDeclaration
                {
                    MaterialIndex = 2,
                    strips = [new TriangleStrip { primitive = GXPrimitive.GX_TRIANGLESTRIP, numIndices = 3, indices = [[0], [1], [2]] }]
                },
                // Vertices 13..15 -> out-of-range materialIndex (5), must be skipped
                new TriangleDeclaration
                {
                    MaterialIndex = 5,
                    strips = [new TriangleStrip { primitive = GXPrimitive.GX_TRIANGLESTRIP, numIndices = 3, indices = [[0], [1], [2]] }]
                },
                // Vertices 16..18 -> material 0 (second face for material 0)
                new TriangleDeclaration
                {
                    MaterialIndex = 0,
                    strips = [new TriangleStrip { primitive = GXPrimitive.GX_TRIANGLESTRIP, numIndices = 3, indices = [[0], [1], [2]] }]
                },
            ]
        };

        var sector = CreateNativeAtomicSector(binMesh, CreateNativeDataPlg(nativeData));
        // Material 1 ("unused") intentionally has no triangles
        var world = CreateWorld(sector, CreateMaterial("mat0"), CreateMaterial("unused"), CreateMaterial("mat2"));

        using var objWriter = new StringWriter();
        using var mtlWriter = new StringWriter();
        BSP_IO.WriteBSPtoOBJ(objWriter, mtlWriter, "scene", "scene.MTL", [world], flipUVs: true);

        string[] objLines = ReadLines(objWriter);

        int mat0Idx = Array.IndexOf(objLines, "g scene_mat0");
        int unusedIdx = Array.IndexOf(objLines, "g scene_unused");
        int mat2Idx = Array.IndexOf(objLines, "g scene_mat2");

        Assert.True(mat0Idx > 0);
        Assert.True(unusedIdx > mat0Idx);
        Assert.True(mat2Idx > unusedIdx);

        Assert.Equal("usemtl mat0_m", objLines[mat0Idx + 1]);
        Assert.Equal("f 4/4/4 5/5/5 6/6/6", objLines[mat0Idx + 2]);
        Assert.Equal("f 16/16/16 17/17/17 18/18/18", objLines[mat0Idx + 3]);
        Assert.Equal(string.Empty, objLines[mat0Idx + 4]);

        Assert.Equal("usemtl unused_m", objLines[unusedIdx + 1]);
        Assert.Equal(string.Empty, objLines[unusedIdx + 2]);

        Assert.Equal("usemtl mat2_m", objLines[mat2Idx + 1]);
        Assert.Equal("f 1/1/1 2/2/2 3/3/3", objLines[mat2Idx + 2]);
        Assert.Equal("f 10/10/10 11/11/11 12/12/12", objLines[mat2Idx + 3]);

        // Only the 4 valid-material triangles should be emitted
        Assert.Equal(
            [
                "f 4/4/4 5/5/5 6/6/6",
                "f 16/16/16 17/17/17 18/18/18",
                "f 1/1/1 2/2/2 3/3/3",
                "f 10/10/10 11/11/11 12/12/12",
            ],
            objLines.Where(l => l.StartsWith("f ", StringComparison.Ordinal)).ToArray());
    }

    [Fact]
    public void WriteBSPtoOBJ_NativeGameCube_EmptyStripAndMissingUvAndColorStreams_ExportsCleanly()
    {
        var binMesh = new BinMeshPLG_050E
        {
            numMeshes = 1,
            binMeshList = [new BinMesh { materialIndex = 0, indexCount = 3 }]
        };
        var nativeData = new NativeDataGC
        {
            attr =
            [
                new VertexAttribute<Vertex3>(
                    [new Vertex3(0f, 0f, 0f), new Vertex3(1f, 0f, 0f), new Vertex3(0f, 1f, 0f)],
                    rwGCNVertexAttribute.rwGCNVA_POS),
            ],
            displayList =
            [
                new TriangleDeclaration
                {
                    MaterialIndex = 0,
                    strips =
                    [
                        new TriangleStrip
                        {
                            primitive = GXPrimitive.GX_TRIANGLESTRIP,
                            numIndices = 0,
                            indices = []
                        },
                        new TriangleStrip
                        {
                            primitive = GXPrimitive.GX_TRIANGLESTRIP,
                            numIndices = 3,
                            indices = [[0], [1], [2]]
                        }
                    ]
                }
            ]
        };

        var sector = CreateNativeAtomicSector(binMesh, CreateNativeDataPlg(nativeData));
        var world = CreateWorld(sector, CreateMaterial("plain"));

        using var objWriter = new StringWriter();
        using var mtlWriter = new StringWriter();
        BSP_IO.WriteBSPtoOBJ(objWriter, mtlWriter, "minimal", "minimal.MTL", [world], flipUVs: true);

        string[] objLines = ReadLines(objWriter);
        Assert.Equal(3, objLines.Count(l => l.StartsWith("v ", StringComparison.Ordinal)));
        Assert.DoesNotContain(objLines, l => l.StartsWith("vn ", StringComparison.Ordinal));
        Assert.DoesNotContain(objLines, l => l.StartsWith("vt ", StringComparison.Ordinal));
        Assert.DoesNotContain(objLines, l => l.StartsWith("vc ", StringComparison.Ordinal));
        Assert.Equal(["f 1/1/1 2/2/2 3/3/3"], objLines.Where(l => l.StartsWith("f ", StringComparison.Ordinal)).ToArray());
    }
}
