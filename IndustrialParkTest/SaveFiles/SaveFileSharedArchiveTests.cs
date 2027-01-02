using IndustrialPark;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.SaveFile;
using System;
using System.IO;
using System.Linq;
using Xunit;
using IndustrialPark.Other;

namespace IndustrialParkTest.SaveFiles;

public class SaveFileSharedArchiveTests : IDisposable
{
    private readonly string directory = Path.Combine(Path.GetTempPath(), "HansSharedArchiveTests_" + Guid.NewGuid().ToString("N"));

    public SaveFileSharedArchiveTests()
    {
        foreach (string path in new[] { "font.HIP", "boot.HIP", "plat.HIP", @"mn\mnu4.HIP", @"mn\mnu5.HIP" })
            SaveArchive(path);
    }

    public void Dispose() => Directory.Delete(directory, true);

    private Archive SaveArchive(string relativePath, params EvilHop.Assets.BaseAsset[] assets) => SaveArchive(Platform.GameCube, relativePath, assets);

    private Archive SaveArchive(Platform platform, string relativePath, params EvilHop.Assets.BaseAsset[] assets)
    {
        string path = Path.Combine(directory, relativePath);
        Directory.CreateDirectory(Path.GetDirectoryName(path));
        var archive = new Archive(platform, GameVersion.BFBB, DateTime.Now, "test", false, false, false);
        int layer = archive.AddLayer();
        foreach (var asset in assets)
            archive.AddNewAssetHost(AssetHost.FromEvilHop(asset, GameVersion.BFBB, platform), layer);
        archive.Save(path);
        return archive;
    }

    private static EvilHop.Assets.CounterAsset Counter(string name) => new()
    {
        Id = new EvilHop.Common.AssetId(BKDRHash.Calculate(name)),
        Name = name,
        IsEnabled = true,
        IsPersistent = true
    };

    private static EvilHop.Assets.TimerAsset Timer(string name) => new()
    {
        Id = new EvilHop.Common.AssetId(BKDRHash.Calculate(name)),
        Name = name,
        IsEnabled = true,
        IsPersistent = true
    };

    private sealed class RoomData
    {
        public readonly byte[] Data = new byte[400];
        private int position;

        public RoomData()
        {
            Bits(1, 1);
            Bits(0, 32);
            Bits(0, 32);
        }

        public void Bits(uint value, int width)
        {
            for (int i = 0; i < width; i++, position++)
                if ((value & (1u << i)) != 0)
                    Data[(position / 32) * 4 + 3 - (position % 32) / 8] |= (byte)(1 << (position % 8));
        }

        public void Counter(short count)
        {
            Bits(1, 1);
            Bits(0, 8);
            Bits((byte)(count >> 8), 8);
            Bits((byte)count, 8);
        }

        public void TaskState(byte state) => Bits(state, 8);
    }

    [Fact]
    public void StateRoundTripAndEditsPreserveUnrelatedBitsAndDoNotModifyInputs()
    {
        SaveArchive(@"mn\mnu4.HIP", Counter("shared"));
        SaveArchive(@"hb\hb01.HIP", Counter("local"));
        var room = new RoomData();
        room.Counter(7);
        room.Counter(-123);
        room.Data[399] = 0x80;
        var section = new Section_Scene { SceneID = "HB01", Data = room.Data.ToArray() };
        byte[] original = section.Data.ToArray();
        var state = SaveFileScene.Read(section, directory);
        var shared = state.Assets.Single(a => a.Name == "shared");
        var local = state.Assets.Single(a => a.Name == "local");
        var count = local.Fields.Single(f => f.Name == "Count");

        Assert.Equal((short)-123, count.Value);
        Assert.Equal(original, SaveFileScene.Write(state, directory));
        count.Value = (short)-32000;
        shared.Fields.Single(f => f.Name == "Enabled").Value = 0u;
        Assert.Contains("Count = -32000", SaveFileScene.GenerateReport(state));
        byte[] updated = SaveFileScene.Write(state, directory);
        var expected = new RoomData();
        expected.Bits(0, 1);
        expected.Bits(0, 8);
        expected.Bits(0, 8);
        expected.Bits(7, 8);
        expected.Counter(-32000);
        expected.Data[399] = 0x80;
        Assert.Equal(expected.Data, updated);
        Assert.Equal(original, section.Data);
        var decoded = SaveFileScene.Read(new Section_Scene { SceneID = "HB01", Data = updated }, directory);
        Assert.Equal((short)-32000, decoded.Assets.Single(a => a.Name == "local").Fields.Single(f => f.Name == "Count").Value);
        Assert.Equal(0u, decoded.Assets.Single(a => a.Name == "shared").Fields.Single(f => f.Name == "Enabled").Value);
        Assert.Equal((short)7, decoded.Assets.Single(a => a.Name == "shared").Fields.Single(f => f.Name == "Count").Value);
        Assert.Throws<ArgumentException>(() => count.Value = 123);
        Assert.Throws<ArgumentException>(() => shared.Fields[0].Value = 2u);
        SaveFileScene.Apply(section, state, directory);
        Assert.Equal(updated, section.Data);
        using var serialized = new EndianBinaryWriter(Endianness.Big);
        section.WriteData(serialized);
        Assert.Equal(updated, serialized.ToArray());
        Assert.Throws<InvalidOperationException>(() => SaveFileScene.Apply(section, state, directory));
    }

    [Fact]
    public void FloatAndBitFieldsRoundTripAtUnalignedPositions()
    {
        SaveArchive(@"hb\hb01.HIP", Timer("timer"), Counter("counter"));
        var room = new RoomData();
        room.Bits(1, 1);
        room.Bits(3, 8);
        room.Bits(0x7F, 8);
        room.Bits(0xA1, 8);
        room.Bits(0x23, 8);
        room.Bits(0x45, 8);
        room.Counter(-1);
        var section = new Section_Scene { SceneID = "HB01", Data = room.Data };
        var state = SaveFileScene.Read(section, directory);
        var timer = state.Assets.Single(a => a.Name == "timer");
        Assert.True(float.IsNaN((float)timer.Fields.Single(f => f.Name == "Seconds Left").Value));
        Assert.Equal(section.Data, SaveFileScene.Write(state, directory));
        timer.Fields.Single(f => f.Name == "Seconds Left").Value = -12.5f;
        timer.Fields.Single(f => f.Name == "State").Value = (byte)255;
        byte[] bytes = SaveFileScene.Write(state, directory);
        var expected = new RoomData();
        expected.Bits(1, 1);
        expected.Bits(255, 8);
        expected.Bits(0xC1, 8);
        expected.Bits(0x48, 8);
        expected.Bits(0, 8);
        expected.Bits(0, 8);
        expected.Counter(-1);
        Assert.Equal(expected.Data, bytes);
        var reread = SaveFileScene.Read(new Section_Scene { SceneID = "HB01", Data = bytes }, directory);
        Assert.Equal(-12.5f, reread.Assets.Single(a => a.Name == "timer").Fields.Single(f => f.Name == "Seconds Left").Value);
        Assert.Equal((byte)255, reread.Assets.Single(a => a.Name == "timer").Fields.Single(f => f.Name == "State").Value);
        Assert.Equal((short)-1, reread.Assets.Single(a => a.Name == "counter").Fields.Single(f => f.Name == "Count").Value);
    }

    [Fact]
    public void RejectsChangedLayoutsAndStaleOrWrongSections()
    {
        SaveArchive(@"hb\hb01.HIP", Counter("first"));
        var room = new RoomData();
        room.Counter(1);
        var section = new Section_Scene { SceneID = "HB01", Data = room.Data };
        var state = SaveFileScene.Read(section, directory);
        SaveArchive(@"hb\hb01.HIP", Counter("second"));
        Assert.Throws<InvalidDataException>(() => SaveFileScene.Write(state, directory));
        byte[] original = section.Data.ToArray();
        Assert.Throws<InvalidDataException>(() => SaveFileScene.Apply(section, state, directory));
        Assert.Equal(original, section.Data);
        Assert.Throws<InvalidOperationException>(() => SaveFileScene.Apply(new Section_Scene { SceneID = "JF01", Data = room.Data }, state, directory));
        section.Data[399] ^= 1;
        Assert.Throws<InvalidOperationException>(() => SaveFileScene.Apply(section, state, directory));
    }

    [Fact]
    public void IncompleteRoomCannotBeWrittenOrApplied()
    {
        SaveArchive(@"hb\hb01.HIP", Enumerable.Range(0, 130).Select(i => Counter("counter" + i)).ToArray());
        var room = new RoomData();
        var section = new Section_Scene { SceneID = "HB01", Data = room.Data.ToArray() };
        var state = SaveFileScene.Read(section, directory);
        Assert.NotNull(state.Error);
        Assert.Contains("INCOMPLETE", SaveFileScene.GenerateReport(state));
        Assert.Throws<InvalidDataException>(() => SaveFileScene.Write(state, directory));
        Assert.Throws<InvalidDataException>(() => SaveFileScene.Apply(section, state, directory));
        Assert.Equal(room.Data, section.Data);
    }

    [Fact]
    public void UnvisitedRoomsPreserveAllStaleBytesAndCannotBeMadeVisited()
    {
        SaveArchive(@"hb\hb01.HIP");
        byte[] bytes = Enumerable.Repeat((byte)0xFF, 400).ToArray();
        bytes[3] &= 0xFE;
        var section = new Section_Scene { SceneID = "HB01", Data = bytes };
        var state = SaveFileScene.Read(section, directory);
        Assert.False(state.IsVisited);
        Assert.Empty(state.Assets);
        Assert.Equal(bytes, SaveFileScene.Write(state, directory));
        state.Header[0].Value = 1u;
        Assert.Throws<InvalidOperationException>(() => SaveFileScene.Write(state, directory));
    }

    private static System.ComponentModel.PropertyDescriptorCollection Expanded(object value) =>
        System.ComponentModel.TypeDescriptor.GetConverter(value).GetProperties(value);

    [Fact]
    public void ExpandableInstancesEditIntegersImmediatelyAndSurviveSaveReload()
    {
        SaveArchive(@"hb\hb01.HIP", Counter("counter"), Timer("timer"));
        var room = new RoomData();
        room.Data[399] = 0x80;
        var scene = new Section_Scene { SceneID = "HB01", Data = room.Data.ToArray() };
        scene.LoadInstances(directory);
        var root = System.ComponentModel.TypeDescriptor.GetProperties(scene)["Instances"];
        Assert.True(root.IsReadOnly);
        Assert.True(root.Converter.GetPropertiesSupported());
        Assert.True(root.Attributes[typeof(Newtonsoft.Json.JsonIgnoreAttribute)] is Newtonsoft.Json.JsonIgnoreAttribute);
        object instances = root.GetValue(scene);
        var assets = Expanded(instances).Cast<System.ComponentModel.PropertyDescriptor>().ToArray();
        Assert.Equal(2, assets.Length);
        Assert.All(assets, asset => Assert.True(asset.Converter.GetPropertiesSupported()));
        var counter = assets.Single(a => a.DisplayName.Contains("counter"));
        Assert.Contains("0x", counter.DisplayName);
        Assert.Contains("HB01.HIP", counter.Description);
        object instance = counter.GetValue(instances);
        var fields = Expanded(instance).Cast<System.ComponentModel.PropertyDescriptor>().ToArray();
        Assert.All(fields, field => Assert.Equal(typeof(long), field.PropertyType));
        var count = fields.Single(f => f.DisplayName == "Count");
        var enabled = fields.Single(f => f.DisplayName == "Enabled");
        Assert.False(count.IsReadOnly);
        Assert.Throws<ArgumentOutOfRangeException>(() => count.SetValue(instance, 32768L));
        Assert.Throws<ArgumentOutOfRangeException>(() => count.SetValue(instance, -32769L));
        Assert.Throws<ArgumentOutOfRangeException>(() => enabled.SetValue(instance, 2L));
        Assert.Throws<ArgumentOutOfRangeException>(() => enabled.SetValue(instance, -1L));
        Assert.Throws<ArgumentException>(() => count.SetValue(instance, "1.5"));
        Assert.Equal(room.Data, scene.Data);
        Assert.Equal(0L, count.GetValue(instance));
        count.SetValue(instance, -32768L);
        enabled.SetValue(instance, 1L);
        count.SetValue(instance, 32767L);
        var timer = assets.Single(a => a.DisplayName.Contains("timer")).GetValue(instances);
        var timerFields = Expanded(timer).Cast<System.ComponentModel.PropertyDescriptor>().ToArray();
        var seconds = timerFields.Single(f => f.DisplayName == "Seconds Left");
        Assert.Equal(typeof(float), seconds.PropertyType);
        Assert.IsType<System.ComponentModel.SingleConverter>(seconds.Converter);
        Assert.Contains("floating-point", seconds.Description);
        seconds.SetValue(timer, seconds.Converter.ConvertFromInvariantString("-12.5"));
        Assert.Equal(-12.5f, seconds.GetValue(timer));
        Assert.Throws<ArgumentException>(() => seconds.SetValue(timer, 12L));
        var stateField = timerFields.Single(f => f.DisplayName == "State");
        stateField.SetValue(timer, 255L);
        Assert.Throws<ArgumentOutOfRangeException>(() => stateField.SetValue(timer, 256L));
        var state = SaveFileScene.Read(scene, directory);
        Assert.Equal((short)32767, state.Assets.Single(a => a.Name == "counter").Fields.Single(f => f.Name == "Count").Value);
        Assert.Equal(-12.5f, state.Assets.Single(a => a.Name == "timer").Fields.Single(f => f.Name == "Seconds Left").Value);
        Assert.Equal((byte)0x80, scene.Data[399]);
        Assert.Contains("Count = 32767", SaveFileScene.GenerateReport(state));
        string json = Newtonsoft.Json.JsonConvert.SerializeObject(scene);
        Assert.DoesNotContain("Instances", json);
        Assert.Equal(scene.Data, Newtonsoft.Json.JsonConvert.DeserializeObject<Section_Scene>(json).Data);
        var manager = new SaveFileManager { Blocks = new System.Collections.Generic.List<Block> { new Section_GDAT(), scene } };
        string path = Path.Combine(directory, "edited.dat");
        manager.WriteFile(path, SaveFileGame.BFBB, Platform.GameCube, out _);
        byte[] raw = File.ReadAllBytes(path);
        var reloaded = new SaveFileManager();
        reloaded.ReadFile(new byte[0x6040].Concat(raw).ToArray(), SaveFileGame.BFBB, Platform.GameCube);
        var savedScene = reloaded.Blocks.OfType<Section_Scene>().Single();
        savedScene.LoadInstances(directory);
        Assert.Equal(scene.Data, savedScene.Data);
        int size = System.Buffers.Binary.BinaryPrimitives.ReadInt32BigEndian(raw.AsSpan(8));
        Assert.Equal(Section_GDAT.CalculateChecksum(raw.AsSpan(16, size - 16)),
            System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(raw.AsSpan(12)));
    }

    [Theory]
    [InlineData(Platform.GameCube)]
    [InlineData(Platform.PlayStation2)]
    public async System.Threading.Tasks.Task NestedPropertyEditsKeepTheHansTreeExpanded(Platform platform)
    {
        SaveArchive(@"hb\hb01.HIP", Counter("counter"));
        var completion = new System.Threading.Tasks.TaskCompletionSource(System.Threading.Tasks.TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new System.Threading.Thread(() =>
        {
            try
            {
                using var form = new HansMainForm();
                const System.Reflection.BindingFlags flags = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic;
                void SetField(string name, object value) => typeof(HansMainForm).GetField(name, flags).SetValue(form, value);
                byte[] room = new byte[400];
                room[platform == Platform.GameCube ? 3 : 0] = 1;
                var scene = new Section_Scene { SceneID = "HB01", Data = room, SavePlatform = platform };
                var manager = new SaveFileManager { Blocks = new System.Collections.Generic.List<Block> { scene } };
                SetField("saveFileManager", manager);
                SetField("loadedGame", SaveFileGame.BFBB);
                SetField("loadedPlatform", platform);
                SetField("gameFolder", directory);
                var list = (System.Windows.Forms.ListBox)typeof(HansMainForm).GetField("listBoxBlocks", flags).GetValue(form);
                var grid = (System.Windows.Forms.PropertyGrid)typeof(HansMainForm).GetField("propertyGridSectionEditor", flags).GetValue(form);
                list.Items.Add(scene.SceneID);
                list.SelectedIndex = 0;
                grid.CreateControl();
                Assert.Equal(System.Windows.Forms.FormBorderStyle.Sizable, form.FormBorderStyle);
                var status = (System.Windows.Forms.StatusStrip)typeof(HansMainForm).GetField("statusStripPaths", flags).GetValue(form);
                var saveStatus = (System.Windows.Forms.ToolStripStatusLabel)status.Items[0];
                var folderStatus = (System.Windows.Forms.ToolStripStatusLabel)status.Items[1];
                Assert.True(status.ShowItemToolTips);
                Assert.Equal("Save: (not selected)", saveStatus.Text);
                string OverflowingPath(System.Windows.Forms.ToolStripStatusLabel label, string prefix, string start, string end, char character)
                {
                    string middle = "";
                    while (System.Windows.Forms.TextRenderer.MeasureText(prefix + start + middle + end, label.Font).Width <= label.Width + 50)
                        middle += character;
                    return start + middle + end;
                }
                string longSave = OverflowingPath(saveStatus, "Save: ", @"C:\saves\", @"\SpongeBob00", 'a');
                string longFolder = OverflowingPath(folderStatus, "Game folder: ", @"D:\games\", @"\files", 'b');
                SetField("currentFile", longSave);
                SetField("gameFolder", longFolder);
                typeof(HansMainForm).GetMethod("UpdatePathStatus", flags).Invoke(form, null);
                Assert.Equal("Hans", form.Text);
                Assert.Equal("Save: " + longSave, saveStatus.ToolTipText);
                Assert.Equal("Game folder: " + longFolder, folderStatus.ToolTipText);
                foreach (var label in new[] { saveStatus, folderStatus })
                {
                    Assert.Contains("...", label.Text);
                    Assert.True(System.Windows.Forms.TextRenderer.MeasureText(label.Text, label.Font).Width <= label.Width);
                }
                Assert.StartsWith(@"Save: C:\", saveStatus.Text);
                Assert.EndsWith(@"\SpongeBob00", saveStatus.Text);
                Assert.StartsWith(@"Game folder: D:\", folderStatus.Text);
                Assert.EndsWith(@"\files", folderStatus.Text);
                Assert.True(grid.Bottom <= status.Top);
                Assert.True(list.Parent.Bottom <= status.Top);
                string compactSave = saveStatus.Text;
                string compactFolder = folderStatus.Text;
                var originalClientSize = form.ClientSize;
                form.ClientSize = new System.Drawing.Size(originalClientSize.Width + 300, originalClientSize.Height);
                Assert.Equal("Save: " + longSave, saveStatus.Text);
                Assert.Equal("Game folder: " + longFolder, folderStatus.Text);
                form.ClientSize = originalClientSize;
                Assert.Equal(compactSave, saveStatus.Text);
                Assert.Equal(compactFolder, folderStatus.Text);
                SetField("currentFile", @"C:\save");
                SetField("gameFolder", directory);
                typeof(HansMainForm).GetMethod("UpdatePathStatus", flags).Invoke(form, null);
                Assert.Equal(@"Save: C:\save", saveStatus.Text);
                var originalGridSize = grid.Size;
                int originalListHeight = list.Height;
                var buttons = list.Parent.Controls.OfType<System.Windows.Forms.Button>().ToArray();
                var bottomMargins = buttons.Select(button => list.Parent.Height - button.Bottom).ToArray();
                form.ClientSize = new System.Drawing.Size(originalClientSize.Width + 300, originalClientSize.Height + 200);
                Assert.Equal(originalGridSize.Width + 300, grid.Width);
                Assert.Equal(originalGridSize.Height + 200, grid.Height);
                Assert.True(list.Height > originalListHeight);
                Assert.Equal(bottomMargins, buttons.Select(button => list.Parent.Height - button.Bottom));
                Assert.True(list.Bottom <= buttons.Min(button => button.Top));
                form.ClientSize = originalClientSize;
                Assert.Equal(originalGridSize, grid.Size);
                var instances = scene.Instances;
                Assert.NotNull(instances);
                var root = grid.SelectedGridItem;
                while (root.Parent != null)
                    root = root.Parent;
                Assert.Equal(System.Windows.Forms.PropertySort.NoSort, grid.PropertySort);
                var instancesItem = root.GridItems.Cast<System.Windows.Forms.GridItem>()
                    .Single(item => item.Label == "Instances");
                instancesItem.Expanded = true;
                var assetItem = instancesItem.GridItems[0];
                assetItem.Expanded = true;
                Assert.Equal(new[] { "Enabled", "State", "Count" },
                    assetItem.GridItems.Cast<System.Windows.Forms.GridItem>().Select(item => item.Label));
                var fieldItem = assetItem.GridItems.Cast<System.Windows.Forms.GridItem>().Single(item => item.Label == "Count");
                grid.SelectedGridItem = fieldItem;
                int reselections = 0;
                list.SelectedIndexChanged += (_, _) => reselections++;
                foreach (long value in new[] { 12L, -34L })
                {
                    object previous = fieldItem.Value;
                    fieldItem.PropertyDescriptor.SetValue(assetItem.Value, value);
                    typeof(System.Windows.Forms.PropertyGrid).GetMethod("OnPropertyValueChanged", flags).Invoke(grid,
                        new object[] { new System.Windows.Forms.PropertyValueChangedEventArgs(fieldItem, previous) });
                    Assert.Equal(0, reselections);
                    Assert.Same(instances, scene.Instances);
                    Assert.Same(fieldItem, grid.SelectedGridItem);
                    Assert.True(instancesItem.Expanded);
                    Assert.True(assetItem.Expanded);
                    Assert.Equal(value, fieldItem.Value);
                    Assert.Equal((short)value, SaveFileScene.Read(scene, directory).Assets.Single().Fields.Single(f => f.Name == "Count").Value);
                }
                completion.SetResult();
            }
            catch (Exception ex)
            {
                completion.SetException(ex);
            }
        });
        thread.SetApartmentState(System.Threading.ApartmentState.STA);
        thread.Start();
        await completion.Task;
    }

    [Fact]
    public void ExpandableEditsRejectStaleBuffersAndRollbackOnLayoutChanges()
    {
        SaveArchive(@"hb\hb01.HIP", Counter("counter"));
        var scene = new Section_Scene { SceneID = "HB01", Data = new RoomData().Data };
        scene.LoadInstances(directory);
        object instance = Expanded(scene.Instances)[0].GetValue(scene.Instances);
        var field = Expanded(instance)[0];
        long previous = (long)field.GetValue(instance);
        byte[] original = scene.Data.ToArray();
        SaveArchive(@"hb\hb01.HIP", Counter("replacement"));
        Assert.Throws<InvalidDataException>(() => field.SetValue(instance, previous ^ 1));
        Assert.Equal(previous, field.GetValue(instance));
        Assert.Equal(original, scene.Data);
        scene.Data[399] ^= 1;
        Assert.Throws<InvalidOperationException>(() => field.SetValue(instance, previous ^ 1));
        scene.LoadInstances(directory);
        Assert.NotNull(scene.Instances);
    }

    [Fact]
    public void InstancesRequireCompleteContextAndUnvisitedScenesHaveNoEditableFields()
    {
        SaveArchive(@"hb\hb01.HIP", Counter("counter"));
        var scene = new Section_Scene { SceneID = "HB01" };
        scene.LoadInstances(directory);
        Assert.Empty(Expanded(scene.Instances).Cast<System.ComponentModel.PropertyDescriptor>());
        Assert.Contains("Unvisited", scene.Instances.ToString());
        SaveArchive(@"hb\hb01.HIP", Enumerable.Range(0, 130).Select(i => Counter("counter" + i)).ToArray());
        scene.Data = new RoomData().Data;
        Assert.Throws<InvalidDataException>(() => scene.LoadInstances(directory));
        Assert.Null(scene.Instances);
        File.Delete(Path.Combine(directory, @"mn\mnu5.HIP"));
        Assert.Throws<FileNotFoundException>(() => scene.LoadInstances(directory));
        Assert.Null(scene.Instances);
    }

    [Theory]
    [InlineData(Platform.GameCube)]
    [InlineData(Platform.PlayStation2)]
    public void Ps2ScenesUseSaveByteOrderWithEitherArchivePlatform(Platform archivePlatform)
    {
        foreach (string path in new[] { "font.HIP", "boot.HIP", "plat.HIP", @"mn\mnu4.HIP", @"mn\mnu5.HIP" })
            SaveArchive(archivePlatform, path);
        SaveArchive(archivePlatform, @"hb\hb01.HIP", Counter("counter"), Timer("timer"));
        byte[] data = Enumerable.Repeat((byte)0xA5, 400).ToArray();
        SaveFilePs2Tests.Put(data, 0, 1, 1);
        SaveFilePs2Tests.Put(data, 1, 32, BitConverter.SingleToUInt32Bits(1.5f));
        SaveFilePs2Tests.Put(data, 33, 32, BitConverter.SingleToUInt32Bits(-2f));
        SaveFilePs2Tests.Put(data, 65, 1, 1);
        SaveFilePs2Tests.Put(data, 66, 8, 2);
        SaveFilePs2Tests.Put(data, 74, 32, BitConverter.SingleToUInt32Bits(12.5f));
        SaveFilePs2Tests.Put(data, 106, 1, 1);
        SaveFilePs2Tests.Put(data, 107, 8, 1);
        SaveFilePs2Tests.Put(data, 115, 16, unchecked((ushort)-1234));
        var scene = new Section_Scene { SceneID = "HB01", Data = data.ToArray(), SavePlatform = Platform.PlayStation2 };
        var state = SaveFileScene.Read(scene, directory);
        Assert.Null(state.Error);
        Assert.True(state.CompleteContext);
        Assert.Equal(Platform.PlayStation2, state.SavePlatform);
        Assert.Equal(1.5f, state.Header[1].Value);
        Assert.Equal(-2f, state.Header[2].Value);
        Assert.Equal(12.5f, state.Assets.Single(a => a.Name == "timer").Fields.Single(f => f.Name == "Seconds Left").Value);
        Assert.Equal((short)-1234, state.Assets.Single(a => a.Name == "counter").Fields.Single(f => f.Name == "Count").Value);
        Assert.Equal(data, SaveFileScene.Write(state, directory));
        string report = SaveFileScene.GenerateReport(state);
        Assert.Contains("BFBB PS2 room bit report", report);
        Assert.Contains("Data byte = n/8", report);
        Assert.Contains("Count = -1234", report);
        scene.LoadInstances(directory);
        var timer = Expanded(scene.Instances).Cast<System.ComponentModel.PropertyDescriptor>().Single(p => p.DisplayName.Contains("timer")).GetValue(scene.Instances);
        var seconds = Expanded(timer).Cast<System.ComponentModel.PropertyDescriptor>().Single(p => p.DisplayName == "Seconds Left");
        Assert.Equal(typeof(float), seconds.PropertyType);
        seconds.SetValue(timer, -2.25f);
        SaveFilePs2Tests.Put(data, 74, 32, BitConverter.SingleToUInt32Bits(-2.25f));
        var counter = Expanded(scene.Instances).Cast<System.ComponentModel.PropertyDescriptor>().Single(p => p.DisplayName.Contains("counter")).GetValue(scene.Instances);
        var count = Expanded(counter).Cast<System.ComponentModel.PropertyDescriptor>().Single(p => p.DisplayName == "Count");
        count.SetValue(counter, -32768L);
        SaveFilePs2Tests.Put(data, 115, 16, 0x8000);
        Assert.Throws<ArgumentOutOfRangeException>(() => count.SetValue(counter, -32769L));
        Assert.Equal(data, scene.Data);
        Assert.Equal(-2.25f, seconds.GetValue(timer));
        Assert.Equal(-32768L, count.GetValue(counter));
        var updated = SaveFileScene.Read(scene, directory);
        Assert.Equal(data, SaveFileScene.Write(updated, directory));
        byte[] bigData = SaveFileScene.ConvertTo(scene, Platform.GameCube, directory);
        var bigScene = new Section_Scene { SceneID = scene.SceneID, Data = bigData };
        var bigState = SaveFileScene.Read(bigScene, directory);
        Assert.Equal(-2.25f, bigState.Assets.Single(a => a.Name == "timer").Fields.Single(f => f.Name == "Seconds Left").Value);
        Assert.Equal((short)-32768, bigState.Assets.Single(a => a.Name == "counter").Fields.Single(f => f.Name == "Count").Value);
        Assert.Equal(1.5f, bigState.Header[1].Value);
        Assert.Equal(-2f, bigState.Header[2].Value);
        Assert.Equal(data, SaveFileScene.ConvertTo(bigScene, Platform.PlayStation2, directory));
        Assert.Equal(data, scene.Data);
        var wrongPlatform = new Section_Scene { SceneID = scene.SceneID, Data = scene.Data.ToArray() };
        Assert.Throws<InvalidOperationException>(() => SaveFileScene.Apply(wrongPlatform, updated, directory));
    }

    [Fact]
    public void SelectedFolderRequiresSharedArchivesAndSceneCanBeReadWithoutAnOpenArchive()
    {
        SaveArchive(@"hb\hb01.HIP", Counter("first"));
        SaveArchive(@"jf\jf01.HIP", Counter("second"));
        Assert.Equal(directory, SaveFileScene.ValidateGameFolder(directory));
        var room = new RoomData();
        room.Counter(42);
        var state = SaveFileScene.Read(new Section_Scene { SceneID = "JF01", Data = room.Data }, directory);
        Assert.Equal("second", Assert.Single(state.Assets).Name);
        Assert.Throws<FileNotFoundException>(() => SaveFileScene.Read(new Section_Scene { SceneID = "JF02", Data = room.Data }, directory));
        File.Delete(Path.Combine(directory, @"mn\mnu5.HIP"));
        Assert.Throws<FileNotFoundException>(() => SaveFileScene.ValidateGameFolder(directory));
    }

    private static string CrossPlatformScenePath(string sceneId) =>
        Path.Combine(sceneId.Substring(0, 2), sceneId + ".HIP");

    [Fact]
    public void StaticLookupTablesReuseSameInstances()
    {
        Assert.Same(SaveFileScene.EmptyFormat, SaveFileScene.EmptyFormat);
        Assert.Same(SaveFileScene.BaseFormat, SaveFileScene.BaseFormat);
        Assert.Same(SaveFileScene.TimerFormat, SaveFileScene.TimerFormat);
        Assert.Same(SaveFileScene.CounterFormat, SaveFileScene.CounterFormat);
        Assert.Same(SaveFileScene.EntFormat, SaveFileScene.EntFormat);
        Assert.Same(SaveFileScene.PickupFormat, SaveFileScene.PickupFormat);
        Assert.Same(SaveFileScene.ButtonFormat, SaveFileScene.ButtonFormat);
        Assert.Same(SaveFileScene.DestructibleObjectFormat, SaveFileScene.DestructibleObjectFormat);
        Assert.Same(SaveFileScene.TeleportBoxFormat, SaveFileScene.TeleportBoxFormat);
        Assert.Same(SaveFileScene.TaskBoxFormat, SaveFileScene.TaskBoxFormat);
        Assert.Same(SaveFileScene.AssetOrder, SaveFileScene.AssetOrder);
        Assert.Equal(50, SaveFileScene.AssetOrder.Count);
    }

    [Fact]
    public void MultiSceneWriteFileReusesCachedSharedArchives()
    {
        (SaveFileManager manager, int sceneCount, string coldOut, string warmOut) = BuildMultiSceneWriteFixture("beh");

        SaveFileScene.ClearReportArchiveCache();
        manager.WriteFile(coldOut, SaveFileGame.BFBB, Platform.PlayStation2, out _, directory);
        long coldOpens = SaveFileScene.ReportArchiveOpenCount;

        // 5 shared HIPs + 6 scene HIPs + 1 HOP = 12 opens (instead of 6 * 5 + 6 + 1 = 37).
        Assert.Equal(5 + sceneCount + 1, coldOpens);

        SaveFileScene.ResetReportArchiveOpenCount();
        manager.WriteFile(warmOut, SaveFileGame.BFBB, Platform.PlayStation2, out _, directory);
        long warmOpens = SaveFileScene.ReportArchiveOpenCount;

        Assert.Equal(0L, warmOpens);
        Assert.Equal(File.ReadAllBytes(coldOut), File.ReadAllBytes(warmOut));
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void MultiSceneWriteFileWarmCacheReducesAllocations()
    {
        (SaveFileManager manager, int sceneCount, string coldOut, string warmOut) = BuildMultiSceneWriteFixture("alloc");

        // Warm up JIT before measuring allocations.
        manager.WriteFile(coldOut, SaveFileGame.BFBB, Platform.PlayStation2, out _, directory);

        SaveFileScene.ClearReportArchiveCache();
        long coldAllocBefore = GC.GetAllocatedBytesForCurrentThread();
        manager.WriteFile(coldOut, SaveFileGame.BFBB, Platform.PlayStation2, out _, directory);
        long coldAlloc = GC.GetAllocatedBytesForCurrentThread() - coldAllocBefore;
        long coldOpens = SaveFileScene.ReportArchiveOpenCount;
        Assert.Equal(5 + sceneCount + 1, coldOpens);

        SaveFileScene.ResetReportArchiveOpenCount();
        long warmAllocBefore = GC.GetAllocatedBytesForCurrentThread();
        manager.WriteFile(warmOut, SaveFileGame.BFBB, Platform.PlayStation2, out _, directory);
        long warmAlloc = GC.GetAllocatedBytesForCurrentThread() - warmAllocBefore;
        long warmOpens = SaveFileScene.ReportArchiveOpenCount;

        Assert.Equal(0L, warmOpens);
        Assert.Equal(File.ReadAllBytes(coldOut), File.ReadAllBytes(warmOut));
        Assert.True(warmAlloc < coldAlloc / 2,
            $"Expected warm WriteFile allocations ({warmAlloc:N0} B) to be less than half of cold allocations ({coldAlloc:N0} B).");
    }

    private (SaveFileManager Manager, int SceneCount, string ColdOut, string WarmOut) BuildMultiSceneWriteFixture(string suffix)
    {
        SaveArchive(@"mn\mnu4.HIP", Enumerable.Range(0, 20).Select(i => Counter("shared_" + i)).ToArray());
        string[] sceneIds = { "HB01", "HB02", "JF01", "JF02", "BB01", "BB02" };
        var blocks = new System.Collections.Generic.List<Block> { new Section_GDAT() };
        foreach (string id in sceneIds)
        {
            SaveArchive(CrossPlatformScenePath(id), Enumerable.Range(0, 10).Select(i => Counter(id + "_c_" + i)).ToArray());
            var room = new RoomData();
            for (int i = 0; i < 30; i++)
                room.Counter((short)(i + 1));
            blocks.Add(new Section_Scene { SceneID = id, Data = room.Data, SavePlatform = Platform.GameCube });
        }

        // Add a .HOP archive for HB01 to verify HOP descriptors are also cached.
        SaveArchive(Path.Combine("HB", "HB01.HOP"), Counter("hb01_hop_counter"));

        var manager = new SaveFileManager { Blocks = blocks };
        string coldOut = Path.Combine(directory, $"cold_ps2_{suffix}.dat");
        string warmOut = Path.Combine(directory, $"warm_ps2_{suffix}.dat");
        return (manager, sceneIds.Length, coldOut, warmOut);
    }

    [Fact]
    public void RepeatedSceneWriteEditsUseCache()
    {
        SaveArchive(@"mn\mnu4.HIP", Enumerable.Range(0, 20).Select(i => Counter("shared_" + i)).ToArray());
        SaveArchive(CrossPlatformScenePath("HB01"), Enumerable.Range(0, 15).Select(i => Counter("local_" + i)).ToArray());

        var room = new RoomData();
        for (int i = 0; i < 35; i++)
            room.Counter((short)i);

        var section = new Section_Scene { SceneID = "HB01", Data = room.Data, SavePlatform = Platform.GameCube };
        var state = SaveFileScene.Read(section, directory);
        var targetField = state.Assets.Single(a => a.Name == "local_0").Fields.Single(f => f.Name == "Count");

        targetField.Value = (short)1;
        byte[] initialBytes = SaveFileScene.Write(state, directory);

        SaveFileScene.ClearReportArchiveCache();
        targetField.Value = (short)42;
        byte[] uncachedBytes = SaveFileScene.Write(state, directory);
        Assert.Equal(6L, SaveFileScene.ReportArchiveOpenCount);

        SaveFileScene.ResetReportArchiveOpenCount();
        byte[] lastCachedBytes = null;
        for (short i = 0; i < 10; i++)
        {
            targetField.Value = (short)(i == 9 ? 42 : i + 10);
            lastCachedBytes = SaveFileScene.Write(state, directory);
        }

        Assert.Equal(0L, SaveFileScene.ReportArchiveOpenCount);
        Assert.Equal(uncachedBytes, lastCachedBytes);
        Assert.NotEqual(initialBytes, lastCachedBytes);
    }

    [Fact]
    [Trait("Category", "Allocation")]
    public void RepeatedSceneWriteEditsReduceAllocations()
    {
        SaveArchive(@"mn\mnu4.HIP", Enumerable.Range(0, 20).Select(i => Counter("shared_" + i)).ToArray());
        SaveArchive(CrossPlatformScenePath("HB01"), Enumerable.Range(0, 15).Select(i => Counter("local_" + i)).ToArray());

        var room = new RoomData();
        for (int i = 0; i < 35; i++)
            room.Counter((short)i);

        var section = new Section_Scene { SceneID = "HB01", Data = room.Data, SavePlatform = Platform.GameCube };
        var state = SaveFileScene.Read(section, directory);
        var targetField = state.Assets.Single(a => a.Name == "local_0").Fields.Single(f => f.Name == "Count");

        // Warm up JIT.
        targetField.Value = (short)1;
        byte[] warmupBytes = SaveFileScene.Write(state, directory);

        // Measure uncached Write (cache cleared before write).
        SaveFileScene.ClearReportArchiveCache();
        targetField.Value = (short)42;
        long uncachedAllocBefore = GC.GetAllocatedBytesForCurrentThread();
        byte[] uncachedBytes = SaveFileScene.Write(state, directory);
        long uncachedAlloc = GC.GetAllocatedBytesForCurrentThread() - uncachedAllocBefore;
        Assert.Equal(6L, SaveFileScene.ReportArchiveOpenCount);

        // Measure 10 cached sequential edits.
        SaveFileScene.ResetReportArchiveOpenCount();
        long cachedAllocBefore = GC.GetAllocatedBytesForCurrentThread();
        byte[] lastCachedBytes = null;
        for (short i = 0; i < 10; i++)
        {
            targetField.Value = (short)(i == 9 ? 42 : i + 10);
            lastCachedBytes = SaveFileScene.Write(state, directory);
        }
        long cachedAlloc = GC.GetAllocatedBytesForCurrentThread() - cachedAllocBefore;

        Assert.Equal(0L, SaveFileScene.ReportArchiveOpenCount);
        Assert.Equal(uncachedBytes, lastCachedBytes);
        Assert.NotEqual(warmupBytes, lastCachedBytes);
        Assert.True(cachedAlloc < uncachedAlloc,
            $"Expected 10 cached Write edits ({cachedAlloc:N0} B) to allocate less than a single uncached Write ({uncachedAlloc:N0} B).");
    }

    [Fact]
    public void CacheInvalidatesOnModifiedTimestampSizeAndSharedArchiveChanges()
    {
        string sceneRelative = CrossPlatformScenePath("HB01");
        string sceneFullPath = Path.Combine(directory, sceneRelative);
        SaveArchive(sceneRelative, Counter("alpha"));

        var room = new RoomData();
        room.Counter(1);
        var section = new Section_Scene { SceneID = "HB01", Data = room.Data, SavePlatform = Platform.GameCube };

        SaveFileScene.ClearReportArchiveCache();
        var state = SaveFileScene.Read(section, directory);
        Assert.Equal(6L, SaveFileScene.ReportArchiveOpenCount);

        // Overwrite with same-length asset name ("bravo") while preserving the exact same timestamp (racy-clean).
        DateTime originalWriteUtc = File.GetLastWriteTimeUtc(sceneFullPath);
        SaveArchive(sceneRelative, Counter("bravo"));
        File.SetLastWriteTimeUtc(sceneFullPath, originalWriteUtc);

        SaveFileScene.ResetReportArchiveOpenCount();
        Assert.Throws<InvalidDataException>(() => SaveFileScene.Write(state, directory));
        Assert.Equal(1L, SaveFileScene.ReportArchiveOpenCount);

        // Re-read with updated archive, then overwrite with bumped timestamp (same length).
        var afterSameTick = SaveFileScene.Read(section, directory);
        SaveArchive(sceneRelative, Counter("delta"));
        File.SetLastWriteTimeUtc(sceneFullPath, originalWriteUtc.AddSeconds(2));

        SaveFileScene.ResetReportArchiveOpenCount();
        Assert.Throws<InvalidDataException>(() => SaveFileScene.Write(afterSameTick, directory));
        Assert.Equal(1L, SaveFileScene.ReportArchiveOpenCount);

        // Re-read with updated archive, then replace with a different-sized archive.
        var refreshed = SaveFileScene.Read(section, directory);
        SaveArchive(sceneRelative, Counter("bravo"), Counter("charlie_extra_asset"));
        SaveFileScene.ResetReportArchiveOpenCount();
        Assert.Throws<InvalidDataException>(() => SaveFileScene.Write(refreshed, directory));
        Assert.Equal(1L, SaveFileScene.ReportArchiveOpenCount);

        // Modify a shared archive and confirm Write detects stale layout.
        var afterSecond = SaveFileScene.Read(section, directory);
        SaveArchive(@"mn\mnu4.HIP", Counter("new_shared_counter"));
        SaveFileScene.ResetReportArchiveOpenCount();
        Assert.Throws<InvalidDataException>(() => SaveFileScene.Write(afterSecond, directory));
        Assert.Equal(1L, SaveFileScene.ReportArchiveOpenCount);
    }

    [Fact]
    public void MissingAndCorruptArchivesThrowEveryTimeAndNeverLeaveStaleCacheEntries()
    {
        string sceneRelative = CrossPlatformScenePath("HB01");
        string sceneFullPath = Path.Combine(directory, sceneRelative);
        SaveArchive(sceneRelative, Counter("counter"));

        var room = new RoomData();
        room.Counter(5);
        var section = new Section_Scene { SceneID = "HB01", Data = room.Data, SavePlatform = Platform.GameCube };

        SaveFileScene.ClearReportArchiveCache();
        var initial = SaveFileScene.Read(section, directory);
        Assert.Single(initial.Assets);

        // Delete scene archive: must throw FileNotFoundException every time and evict cached entry.
        File.Delete(sceneFullPath);
        Assert.Throws<FileNotFoundException>(() => SaveFileScene.Read(section, directory));
        Assert.Throws<FileNotFoundException>(() => SaveFileScene.Read(section, directory));

        // Write corrupt bytes to scene archive: must throw InvalidDataException every time without caching.
        File.WriteAllBytes(sceneFullPath, new byte[] { 0xDE, 0xAD, 0xBE, 0xEF, 0x00, 0x01 });
        Assert.Throws<InvalidDataException>(() => SaveFileScene.Read(section, directory));
        Assert.Throws<InvalidDataException>(() => SaveFileScene.Read(section, directory));

        // Restore valid scene archive, then corrupt a shared archive.
        SaveArchive(sceneRelative, Counter("counter"));
        var restored = SaveFileScene.Read(section, directory);
        Assert.Single(restored.Assets);

        string sharedPath = Path.Combine(directory, @"mn\mnu5.HIP");
        File.WriteAllBytes(sharedPath, new byte[] { 0x01, 0x02, 0x03, 0x04 });
        Assert.Throws<InvalidDataException>(() => SaveFileScene.Read(section, directory));
        Assert.Throws<InvalidDataException>(() => SaveFileScene.Read(section, directory));

        File.Delete(sharedPath);
        Assert.Throws<FileNotFoundException>(() => SaveFileScene.Read(section, directory));
    }

    [Fact]
    public void InMemoryArchiveReadUsesCallerEditsDirectlyWhileReusingCachedSharedArchives()
    {
        SaveArchive(@"mn\mnu4.HIP", Counter("shared_counter"));
        string sceneRelative = CrossPlatformScenePath("HB01");
        var inMemoryArchive = SaveArchive(sceneRelative, Counter("disk_counter"));

        var room = new RoomData();
        room.Counter(1);
        room.Counter(2);
        room.Counter(3);

        // Prime cache for disk scene and shared archives.
        SaveFileScene.ClearReportArchiveCache();
        var fromDisk = SaveFileScene.Read(new Section_Scene { SceneID = "HB01", Data = room.Data, SavePlatform = Platform.GameCube }, directory);
        Assert.Equal(new[] { "shared_counter", "disk_counter" }, fromDisk.Assets.Select(a => a.Name));
        Assert.Equal(6L, SaveFileScene.ReportArchiveOpenCount);

        // Mutate in-memory archive without saving to disk.
        inMemoryArchive.AddNewAssetHost(AssetHost.FromEvilHop(Counter("unsaved_counter"), GameVersion.BFBB, Platform.GameCube), 0);

        SaveFileScene.ResetReportArchiveOpenCount();
        var fromMemory = SaveFileScene.Read(inMemoryArchive, Platform.GameCube, room.Data);

        // Must reflect unsaved in-memory asset while reusing the 5 cached shared archives (0 disk opens).
        Assert.Equal(0L, SaveFileScene.ReportArchiveOpenCount);
        Assert.Equal(new[] { "shared_counter", "disk_counter", "unsaved_counter" }, fromMemory.Assets.Select(a => a.Name));
    }

    [Fact]
    public void ReportArchiveCacheIsBoundedAtMaxEntries()
    {
        SaveFileScene.ClearReportArchiveCache();
        var room = new RoomData();
        room.Counter(1);

        for (int i = 0; i < 70; i++)
        {
            string sceneId = $"S{i / 10}{i % 10}A";
            SaveArchive(CrossPlatformScenePath(sceneId), Counter("c_" + i));
            var state = SaveFileScene.Read(new Section_Scene { SceneID = sceneId, Data = room.Data, SavePlatform = Platform.GameCube }, directory);
            Assert.Single(state.Assets);
        }

        Assert.True(SaveFileScene.ReportArchiveCacheCount <= ReportArchiveCache.MaxCacheEntries,
            $"Expected cache count ({SaveFileScene.ReportArchiveCacheCount}) to be <= {ReportArchiveCache.MaxCacheEntries}.");
    }
}
