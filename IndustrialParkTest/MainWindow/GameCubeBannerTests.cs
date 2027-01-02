using System;
using System.Drawing;
using System.IO;
using System.Text;
using Xunit;
using IndustrialPark;
using IndustrialPark.Other;

namespace IndustrialParkTest.MainWindow
{
    public class GameCubeBannerTests
    {
        private static string CreateTempBannerPath() =>
            Path.Combine(Path.GetTempPath(), $"gcbanner-{Guid.NewGuid():N}.bnr");

        private static GameCubeBanner CreateBanner(Bitmap image) =>
            new GameCubeBanner(
                image,
                "Test Title",
                "Test Creator",
                "Test Full Title",
                "Test Full Creator",
                "Test Description");

        [Fact]
        public void DefaultConstructor_SetsImageNullAndEmptyMetadata()
        {
            var banner = new GameCubeBanner();

            Assert.Null(banner.Image);
            Assert.Equal(string.Empty, banner.Title);
            Assert.Equal(string.Empty, banner.Creator);
            Assert.Equal(string.Empty, banner.TitleFull);
            Assert.Equal(string.Empty, banner.CreatorFull);
            Assert.Equal(string.Empty, banner.Description);
        }

        [Fact]
        public void ImportFromFile_ReadsImageAndMetadata()
        {
            byte[] data = new byte[GameCubeBanner.FILE_SIZE];
            Encoding.ASCII.GetBytes("BNR1").CopyTo(data, 0);
            data[0x20] = 0xFC;
            data[0x21] = 0x00;
            Encoding.ASCII.GetBytes("Title").CopyTo(data, 0x1820);
            Encoding.ASCII.GetBytes("Creator").CopyTo(data, 0x1840);
            Encoding.ASCII.GetBytes("Full Title").CopyTo(data, 0x1860);
            Encoding.ASCII.GetBytes("Full Creator").CopyTo(data, 0x18A0);
            Encoding.ASCII.GetBytes("First\nSecond").CopyTo(data, 0x18E0);
            string path = CreateTempBannerPath();
            try
            {
                File.WriteAllBytes(path, data);
                GameCubeBanner imported = GameCubeBanner.ImportFromFile(path);
                Assert.NotNull(imported);
                using (imported.Image)
                {
                    Assert.Equal(Color.FromArgb(255, 248, 0, 0).ToArgb(), imported.Image.GetPixel(0, 0).ToArgb());
                    Assert.Equal("Title", imported.Title);
                    Assert.Equal("Creator", imported.Creator);
                    Assert.Equal("Full Title", imported.TitleFull);
                    Assert.Equal("Full Creator", imported.CreatorFull);
                    Assert.Equal("First\r\nSecond", imported.Description);
                }
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        [Theory]
        [InlineData(0)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(0x181F)]
        [InlineData(0x183F)]
        [InlineData(0x185F)]
        [InlineData(0x189F)]
        [InlineData(0x18DF)]
        [InlineData(0x195F)]
        public void ImportFromFile_RejectsTruncatedBanner(int length)
        {
            byte[] data = new byte[length];
            byte[] magic = Encoding.ASCII.GetBytes("BNR1");
            Array.Copy(magic, data, Math.Min(magic.Length, length));
            string path = CreateTempBannerPath();
            try
            {
                File.WriteAllBytes(path, data);
                Assert.Null(GameCubeBanner.ImportFromFile(path));
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        [Theory]
        [InlineData(0)]
        [InlineData(3)]
        [InlineData(4)]
        [InlineData(0x1F)]
        [InlineData(0x195F)]
        public void ImportFromStream_RejectsTruncatedBannerAndLeavesStreamOpen(int length)
        {
            byte[] data = new byte[length];
            byte[] magic = Encoding.ASCII.GetBytes("BNR1");
            Array.Copy(magic, data, Math.Min(magic.Length, length));

            using var stream = new MemoryStream(data);
            Assert.Null(GameCubeBanner.ImportFromStream(stream));
            Assert.True(stream.CanRead);
        }

        [Fact]
        public void ImportFromFile_RejectsInvalidMagic()
        {
            string path = CreateTempBannerPath();
            try
            {
                File.WriteAllBytes(path, Encoding.ASCII.GetBytes("BNR2"));
                Assert.Null(GameCubeBanner.ImportFromFile(path));
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        [Fact]
        public void ImportFromFile_MissingFileThrowsFileNotFoundException()
        {
            string path = CreateTempBannerPath();
            Assert.Throws<FileNotFoundException>(() => { _ = GameCubeBanner.ImportFromFile(path); });
        }

        [Fact]
        public void ImportFromStream_NullStreamThrowsArgumentNullException()
        {
            Assert.Throws<ArgumentNullException>(() => { _ = GameCubeBanner.ImportFromStream(null); });
        }

        [Fact]
        public void WriteToStream_NullStreamThrowsArgumentNullException()
        {
            var banner = new GameCubeBanner();
            Assert.Throws<ArgumentNullException>(() => banner.WriteToStream(null));
        }

        [Fact]
        public void Serialize_AndSaveToFile_NullImageFailsWithoutCreatingFile()
        {
            var banner = new GameCubeBanner();
            Assert.Throws<ArgumentNullException>(() => { _ = banner.Serialize(); });

            using var stream = new MemoryStream();
            Assert.Throws<ArgumentNullException>(() => banner.WriteToStream(stream));
            Assert.Equal(0, stream.Length);

            string path = CreateTempBannerPath();
            try
            {
                Assert.False(banner.SaveToFile(path));
                Assert.False(File.Exists(path));
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        [Theory]
        [InlineData(32, 32)]
        [InlineData(96, 16)]
        [InlineData(48, 32)]
        [InlineData(100, 40)]
        public void Serialize_AndSaveToFile_InvalidImageDimensionsFailWithoutCreatingFile(int width, int height)
        {
            using var wrongBitmap = new Bitmap(width, height);
            var banner = CreateBanner(wrongBitmap);

            Assert.Throws<ArgumentException>(() => { _ = banner.Serialize(); });

            using var stream = new MemoryStream();
            Assert.Throws<ArgumentException>(() => banner.WriteToStream(stream));
            Assert.Equal(0, stream.Length);

            string path = CreateTempBannerPath();
            try
            {
                Assert.False(banner.SaveToFile(path));
                Assert.False(File.Exists(path));
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        [Fact]
        public void SaveToFile_Output_Banner_Filesize_Is_Correct()
        {
            string path = CreateTempBannerPath();
            try
            {
                using var image = new Bitmap(GameCubeBanner.IMAGE_WIDTH, GameCubeBanner.IMAGE_HEIGHT);
                var banner = CreateBanner(image);

                Assert.True(banner.SaveToFile(path));
                Assert.Equal(GameCubeBanner.FILE_SIZE, new FileInfo(path).Length);
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        [Fact]
        public void SaveToFile_Magic_Bytes_Are_Correct()
        {
            string path = CreateTempBannerPath();
            try
            {
                using var image = new Bitmap(GameCubeBanner.IMAGE_WIDTH, GameCubeBanner.IMAGE_HEIGHT);
                var banner = CreateBanner(image);

                Assert.True(banner.SaveToFile(path));

                using var stream = File.OpenRead(path);
                using var reader = new BinaryReader(stream);
                string magic = new string(reader.ReadChars(4));
                Assert.Equal(GameCubeBanner.MAGIC, magic);
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        [Fact]
        public void SaveToFile_Short_Game_Title_Is_Correct()
        {
            string path = CreateTempBannerPath();
            try
            {
                using var image = new Bitmap(GameCubeBanner.IMAGE_WIDTH, GameCubeBanner.IMAGE_HEIGHT);
                var banner = CreateBanner(image);

                Assert.True(banner.SaveToFile(path));

                using var stream = File.OpenRead(path);
                using var reader = new BinaryReader(stream);
                reader.BaseStream.Seek(GameCubeBanner.TITLE_OFFSET, SeekOrigin.Begin);
                string title = new string(reader.ReadChars(GameCubeBanner.TITLE_LENGTH)).TrimEnd('\0');
                Assert.Equal("Test Title", title);
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        [Fact]
        public void RoundTrip_StreamAndFile_PreservesPixelsMetadataAndNewlines()
        {
            using var image = new Bitmap(GameCubeBanner.IMAGE_WIDTH, GameCubeBanner.IMAGE_HEIGHT);
            image.SetPixel(0, 0, Color.FromArgb(255, 248, 0, 0));
            image.SetPixel(95, 31, Color.FromArgb(255, 0, 248, 248));
            image.SetPixel(10, 5, Color.FromArgb(0, 120, 64, 32));

            var original = new GameCubeBanner(
                image,
                "Short Title",
                "Short Creator",
                "Full Game Title",
                "Full Creator Name",
                "Line One\r\nLine Two\r\nLine Three");

            using var memoryStream = new MemoryStream();
            original.WriteToStream(memoryStream);
            Assert.Equal(GameCubeBanner.FILE_SIZE, memoryStream.Length);

            memoryStream.Position = 0;
            GameCubeBanner fromStream = GameCubeBanner.ImportFromStream(memoryStream);
            Assert.NotNull(fromStream);
            using (fromStream.Image)
            {
                Assert.Equal(Color.FromArgb(255, 248, 0, 0).ToArgb(), fromStream.Image.GetPixel(0, 0).ToArgb());
                Assert.Equal(Color.FromArgb(255, 0, 248, 248).ToArgb(), fromStream.Image.GetPixel(95, 31).ToArgb());
                Assert.Equal(0, fromStream.Image.GetPixel(10, 5).A);
                Assert.Equal(original.Title, fromStream.Title);
                Assert.Equal(original.Creator, fromStream.Creator);
                Assert.Equal(original.TitleFull, fromStream.TitleFull);
                Assert.Equal(original.CreatorFull, fromStream.CreatorFull);
                Assert.Equal(original.Description, fromStream.Description);
            }

            string path = CreateTempBannerPath();
            try
            {
                Assert.True(original.SaveToFile(path));
                Assert.Equal(GameCubeBanner.FILE_SIZE, new FileInfo(path).Length);

                GameCubeBanner fromFile = GameCubeBanner.ImportFromFile(path);
                Assert.NotNull(fromFile);
                using (fromFile.Image)
                {
                    Assert.Equal(Color.FromArgb(255, 248, 0, 0).ToArgb(), fromFile.Image.GetPixel(0, 0).ToArgb());
                    Assert.Equal(Color.FromArgb(255, 0, 248, 248).ToArgb(), fromFile.Image.GetPixel(95, 31).ToArgb());
                    Assert.Equal(original.Title, fromFile.Title);
                    Assert.Equal(original.Creator, fromFile.Creator);
                    Assert.Equal(original.TitleFull, fromFile.TitleFull);
                    Assert.Equal(original.CreatorFull, fromFile.CreatorFull);
                    Assert.Equal(original.Description, fromFile.Description);
                }
            }
            finally
            {
                if (File.Exists(path))
                    File.Delete(path);
            }
        }

        [Fact]
        public void Serialize_ClampsOverlongMetadataWithoutOverwritingAdjacentSlots()
        {
            using var image = new Bitmap(GameCubeBanner.IMAGE_WIDTH, GameCubeBanner.IMAGE_HEIGHT);
            var banner = new GameCubeBanner(
                image,
                new string('A', GameCubeBanner.TITLE_LENGTH + 15),
                new string('B', GameCubeBanner.CREATOR_LENGTH + 15),
                new string('C', GameCubeBanner.TITLE_FULL_LENGTH + 20),
                new string('D', GameCubeBanner.CREATOR_FULL_LENGTH + 20),
                new string('E', GameCubeBanner.DESCRIPTION_LENGTH + 30));

            byte[] bytes = banner.Serialize();
            Assert.Equal(GameCubeBanner.FILE_SIZE, bytes.Length);

            using var stream = new MemoryStream(bytes);
            GameCubeBanner imported = GameCubeBanner.ImportFromStream(stream);
            Assert.NotNull(imported);
            using (imported.Image)
            {
                Assert.Equal(new string('A', GameCubeBanner.TITLE_LENGTH), imported.Title);
                Assert.Equal(new string('B', GameCubeBanner.CREATOR_LENGTH), imported.Creator);
                Assert.Equal(new string('C', GameCubeBanner.TITLE_FULL_LENGTH), imported.TitleFull);
                Assert.Equal(new string('D', GameCubeBanner.CREATOR_FULL_LENGTH), imported.CreatorFull);
                Assert.Equal(new string('E', GameCubeBanner.DESCRIPTION_LENGTH), imported.Description);
            }
        }

        [Fact]
        public void Serialize_NullMetadataTreatedAsEmptyAndZeroPadded()
        {
            using var image = new Bitmap(GameCubeBanner.IMAGE_WIDTH, GameCubeBanner.IMAGE_HEIGHT);
            var banner = new GameCubeBanner(image, null, null, null, null, null);

            byte[] bytes = banner.Serialize();
            Assert.Equal(GameCubeBanner.FILE_SIZE, bytes.Length);

            for (int i = GameCubeBanner.TITLE_OFFSET; i < GameCubeBanner.FILE_SIZE; i++)
            {
                Assert.Equal(0, bytes[i]);
            }

            using var stream = new MemoryStream(bytes);
            GameCubeBanner imported = GameCubeBanner.ImportFromStream(stream);
            Assert.NotNull(imported);
            using (imported.Image)
            {
                Assert.Equal(string.Empty, imported.Title);
                Assert.Equal(string.Empty, imported.Creator);
                Assert.Equal(string.Empty, imported.TitleFull);
                Assert.Equal(string.Empty, imported.CreatorFull);
                Assert.Equal(string.Empty, imported.Description);
            }
        }

        [Fact]
        public void Serialize_Preserves128thDescriptionByteAt0x195FAfterNewlineNormalization()
        {
            using var image = new Bitmap(GameCubeBanner.IMAGE_WIDTH, GameCubeBanner.IMAGE_HEIGHT);
            // 63 'X' + "\r\n" (normalizes to 1 byte '\n') + 63 'Y' + 'Z' = 128 ASCII bytes
            string descriptionWithCrLf = new string('X', 63) + "\r\n" + new string('Y', 63) + "Z";
            string expectedNormalized = new string('X', 63) + "\n" + new string('Y', 63) + "Z";
            Assert.Equal(GameCubeBanner.DESCRIPTION_LENGTH, expectedNormalized.Length);

            var banner = new GameCubeBanner(image, "T", "C", "TF", "CF", descriptionWithCrLf);
            byte[] bytes = banner.Serialize();

            Assert.Equal(GameCubeBanner.FILE_SIZE, bytes.Length);
            Assert.Equal((byte)'Z', bytes[0x195F]);

            using var stream = new MemoryStream(bytes);
            GameCubeBanner imported = GameCubeBanner.ImportFromStream(stream);
            Assert.NotNull(imported);
            using (imported.Image)
            {
                Assert.Equal(descriptionWithCrLf, imported.Description);
            }
        }

        [Fact]
        public void WriteToStream_PropagatesIOExceptionFromFailingStream()
        {
            using var image = new Bitmap(GameCubeBanner.IMAGE_WIDTH, GameCubeBanner.IMAGE_HEIGHT);
            var banner = CreateBanner(image);
            using var failingStream = new FailingWriteStream();

            Assert.Throws<IOException>(() => banner.WriteToStream(failingStream));
        }

        [Fact]
        public void SaveToFile_ReturnsFalseWithoutLeakingHandleOnWriteError()
        {
            string tempDir = Path.Combine(Path.GetTempPath(), $"gcbanner-dir-{Guid.NewGuid():N}");
            string lockedFile = CreateTempBannerPath();
            Directory.CreateDirectory(tempDir);
            try
            {
                using var image = new Bitmap(GameCubeBanner.IMAGE_WIDTH, GameCubeBanner.IMAGE_HEIGHT);
                var banner = CreateBanner(image);

                // Saving to a directory path fails cleanly
                Assert.False(banner.SaveToFile(tempDir));

                // Saving to a null/empty path fails cleanly
                Assert.False(banner.SaveToFile(null));
                Assert.False(banner.SaveToFile("   "));

                // Saving to a file locked with FileShare.None fails cleanly without leaking a handle
                using (new FileStream(lockedFile, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                {
                    Assert.False(banner.SaveToFile(lockedFile));
                }

                // After lock is released, the file can be written and deleted cleanly
                Assert.True(banner.SaveToFile(lockedFile));
                Assert.Equal(GameCubeBanner.FILE_SIZE, new FileInfo(lockedFile).Length);
            }
            finally
            {
                if (File.Exists(lockedFile))
                    File.Delete(lockedFile);
                if (Directory.Exists(tempDir))
                    Directory.Delete(tempDir, recursive: true);
            }
        }

        private sealed class FailingWriteStream : Stream
        {
            public override bool CanRead => false;
            public override bool CanSeek => false;
            public override bool CanWrite => true;
            public override long Length => 0;
            public override long Position { get => 0; set => throw new NotSupportedException(); }
            public override void Flush() { }
            public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
            public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
            public override void SetLength(long value) => throw new NotSupportedException();
            public override void Write(byte[] buffer, int offset, int count) => throw new IOException("Simulated write failure.");
        }
    }
}
