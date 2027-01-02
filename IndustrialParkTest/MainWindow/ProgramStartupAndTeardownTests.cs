using IndustrialPark;
using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using System.Threading;
using System.Windows.Forms;
using Xunit;
using IndustrialPark.Other;
using IndustrialPark.MainWindow.Forms;

namespace IndustrialParkTest.MainWindow;

[Collection("Asset reference display")]
public class ProgramStartupAndTeardownTests
{
    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   \t\r\n  ")]
    [InlineData("null")]
    [InlineData("{invalid json")]
    [InlineData("[1, 2, 3]")]
    public void DeserializeSettingsOrDefault_InvalidNullOrBlankJson_ReturnsDefaultSettings(string json)
    {
        IPSettings settings = Program.DeserializeSettingsOrDefault(json);

        Assert.NotNull(settings);
        Assert.Equal(SystemColorMode.System, settings.ColorMode);
        Assert.True(settings.ShowAboutOnStartup);
        Assert.True(settings.AutosaveOnClose);
    }

    [Fact]
    public void DeserializeSettingsOrDefault_ValidJson_PreservesConfiguredValues()
    {
        const string json = """
            {
              "ColorMode": 2,
              "ShowAboutOnStartup": false,
              "AutosaveOnClose": false,
              "LastProjectPath": "C:\\Projects\\test.json"
            }
            """;

        IPSettings settings = Program.DeserializeSettingsOrDefault(json);

        Assert.NotNull(settings);
        Assert.Equal(SystemColorMode.Dark, settings.ColorMode);
        Assert.False(settings.ShowAboutOnStartup);
        Assert.False(settings.AutosaveOnClose);
        Assert.Equal(@"C:\Projects\test.json", settings.LastProjectPath);
    }

    [Fact]
    public void ResolveIsDarkMode_DarkAndClassicModes_DoNotReadRegistry()
    {
        int readCount = 0;
        object ReadRegistry()
        {
            readCount++;
            return 0;
        }

        Assert.True(Program.ResolveIsDarkMode(SystemColorMode.Dark, ReadRegistry));
        Assert.False(Program.ResolveIsDarkMode(SystemColorMode.Classic, ReadRegistry));
        Assert.Equal(0, readCount);
    }

    [Fact]
    public void ResolveIsDarkMode_SystemMode_ReturnsTrueOnlyForIntegerZero()
    {
        Assert.True(Program.ResolveIsDarkMode(SystemColorMode.System, () => 0));
        Assert.True(Program.ResolveIsDarkMode(SystemColorMode.System, () => 0L));
        Assert.True(Program.ResolveIsDarkMode(SystemColorMode.System, () => (uint)0));
        Assert.True(Program.ResolveIsDarkMode(SystemColorMode.System, () => (short)0));
        Assert.True(Program.ResolveIsDarkMode(SystemColorMode.System, () => (byte)0));

        Assert.False(Program.ResolveIsDarkMode(SystemColorMode.System, () => 1));
        Assert.False(Program.ResolveIsDarkMode(SystemColorMode.System, () => -1));
        Assert.False(Program.ResolveIsDarkMode(SystemColorMode.System, () => null));
        Assert.False(Program.ResolveIsDarkMode(SystemColorMode.System, () => "0"));
        Assert.False(Program.ResolveIsDarkMode(SystemColorMode.System, () => "not-a-number"));
        Assert.False(Program.ResolveIsDarkMode(SystemColorMode.System, () => false));
        Assert.False(Program.ResolveIsDarkMode(SystemColorMode.System, () => new object()));
        Assert.False(Program.ResolveIsDarkMode(SystemColorMode.System, null));
    }

    [Fact]
    public void ResolveIsDarkMode_SystemMode_ReturnsFalseWhenReaderThrows()
    {
        bool isDark = Program.ResolveIsDarkMode(
            SystemColorMode.System,
            () => throw new UnauthorizedAccessException("registry access denied"));

        Assert.False(isDark);
    }

    [Fact]
    public void DisposeSingletonForms_DisposesAndClearsAllSixSingletonsIdempotently()
    {
        WithSavedSingletonForms(() =>
        {
            var viewConfig = CreateUninitialized<TrackingViewConfig>();
            var viewControls = CreateUninitialized<TrackingViewControls>();
            var aboutBox = CreateUninitialized<TrackingAboutBox>();
            var userTemplateManager = CreateUninitialized<TrackingUserTemplateManager>();
            var buildIso = CreateUninitialized<TrackingBuildISO>();
            var assetIdGenerator = CreateUninitialized<TrackingAssetIDGenerator>();

            Program.ViewConfig = viewConfig;
            Program.ViewControls = viewControls;
            Program.AboutBox = aboutBox;
            Program.UserTemplateManager = userTemplateManager;
            Program.BuildISO = buildIso;
            Program.AssetIDGenerator = assetIdGenerator;

            var errors = new List<Exception>();
            Program.DisposeSingletonForms(errors.Add);

            Assert.Empty(errors);
            Assert.Null(Program.ViewConfig);
            Assert.Null(Program.ViewControls);
            Assert.Null(Program.AboutBox);
            Assert.Null(Program.UserTemplateManager);
            Assert.Null(Program.BuildISO);
            Assert.Null(Program.AssetIDGenerator);

            Assert.Equal(1, viewConfig.DisposeCalls);
            Assert.Equal(1, viewControls.DisposeCalls);
            Assert.Equal(1, aboutBox.DisposeCalls);
            Assert.Equal(1, userTemplateManager.DisposeCalls);
            Assert.Equal(1, buildIso.DisposeCalls);
            Assert.Equal(1, assetIdGenerator.DisposeCalls);

            // Second call must be a safe, idempotent no-op.
            Program.DisposeSingletonForms(errors.Add);

            Assert.Empty(errors);
            Assert.Equal(1, viewConfig.DisposeCalls);
            Assert.Equal(1, viewControls.DisposeCalls);
            Assert.Equal(1, aboutBox.DisposeCalls);
            Assert.Equal(1, userTemplateManager.DisposeCalls);
            Assert.Equal(1, buildIso.DisposeCalls);
            Assert.Equal(1, assetIdGenerator.DisposeCalls);
        });
    }

    [Fact]
    public void DisposeSingletonForms_IsolatesExceptionsAndStillDisposesAndClearsRemainingForms()
    {
        WithSavedSingletonForms(() =>
        {
            var expectedFailure1 = new InvalidOperationException("ViewControls dispose failed");
            var expectedFailure2 = new ObjectDisposedException("BuildISO");

            var viewConfig = CreateUninitialized<TrackingViewConfig>();
            var viewControls = CreateUninitialized<TrackingViewControls>();
            viewControls.ExceptionToThrow = expectedFailure1;
            var aboutBox = CreateUninitialized<TrackingAboutBox>();
            var userTemplateManager = CreateUninitialized<TrackingUserTemplateManager>();
            var buildIso = CreateUninitialized<TrackingBuildISO>();
            buildIso.ExceptionToThrow = expectedFailure2;
            var assetIdGenerator = CreateUninitialized<TrackingAssetIDGenerator>();

            Program.ViewConfig = viewConfig;
            Program.ViewControls = viewControls;
            Program.AboutBox = aboutBox;
            Program.UserTemplateManager = userTemplateManager;
            Program.BuildISO = buildIso;
            Program.AssetIDGenerator = assetIdGenerator;

            var errors = new List<Exception>();
            Program.DisposeSingletonForms(errors.Add);

            Assert.Equal(2, errors.Count);
            Assert.Same(expectedFailure1, errors[0]);
            Assert.Same(expectedFailure2, errors[1]);

            Assert.Null(Program.ViewConfig);
            Assert.Null(Program.ViewControls);
            Assert.Null(Program.AboutBox);
            Assert.Null(Program.UserTemplateManager);
            Assert.Null(Program.BuildISO);
            Assert.Null(Program.AssetIDGenerator);

            Assert.Equal(1, viewConfig.DisposeCalls);
            Assert.Equal(1, viewControls.DisposeCalls);
            Assert.Equal(1, aboutBox.DisposeCalls);
            Assert.Equal(1, userTemplateManager.DisposeCalls);
            Assert.Equal(1, buildIso.DisposeCalls);
            Assert.Equal(1, assetIdGenerator.DisposeCalls);
        });
    }

    [Fact]
    public void DisposeSingletonForm_SkipsAlreadyDisposedFormAndClearsField()
    {
        RunOnSta(() =>
        {
            var instance = new TrackingForm();
            var form = instance;
            form.Dispose();
            Assert.True(form.IsDisposed);
            Assert.Equal(1, instance.DisposeCalls);

            Program.DisposeSingletonForm(ref form);

            Assert.Null(form);
            Assert.Equal(1, instance.DisposeCalls);
        });
    }

    [Fact]
    public void DisposeSingletonForms_WhenAllFieldsAreNull_IsSafeNoOp()
    {
        WithSavedSingletonForms(() =>
        {
            Program.ViewConfig = null;
            Program.ViewControls = null;
            Program.AboutBox = null;
            Program.UserTemplateManager = null;
            Program.BuildISO = null;
            Program.AssetIDGenerator = null;

            var errors = new List<Exception>();
            Program.DisposeSingletonForms(errors.Add);

            Assert.Empty(errors);
        });
    }

    private static T CreateUninitialized<T>() where T : class
    {
        var instance = (T)RuntimeHelpers.GetUninitializedObject(typeof(T));
        GC.SuppressFinalize(instance);
        return instance;
    }

    private static void RunOnSta(Action action, TimeSpan? timeout = null)
    {
        Exception captured = null;
        var thread = new Thread(() =>
        {
            var previousSyncContext = SynchronizationContext.Current;
            using var winFormsSyncContext = new WindowsFormsSynchronizationContext();
            SynchronizationContext.SetSynchronizationContext(winFormsSyncContext);
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ex;
            }
            finally
            {
                SynchronizationContext.SetSynchronizationContext(previousSyncContext);
            }
        })
        {
            IsBackground = true,
        };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(timeout ?? TimeSpan.FromSeconds(30)), "Program startup/teardown STA test did not complete within timeout.");

        if (captured != null)
            ExceptionDispatchInfo.Capture(captured).Throw();
    }

    private static void WithSavedSingletonForms(Action action)
    {
        ViewConfig previousViewConfig = Program.ViewConfig;
        ViewControls previousViewControls = Program.ViewControls;
        AboutBox previousAboutBox = Program.AboutBox;
        UserTemplateManager previousUserTemplateManager = Program.UserTemplateManager;
        BuildISO previousBuildIso = Program.BuildISO;
        AssetIDGenerator previousAssetIdGenerator = Program.AssetIDGenerator;

        try
        {
            action();
        }
        finally
        {
            Program.ViewConfig = previousViewConfig;
            Program.ViewControls = previousViewControls;
            Program.AboutBox = previousAboutBox;
            Program.UserTemplateManager = previousUserTemplateManager;
            Program.BuildISO = previousBuildIso;
            Program.AssetIDGenerator = previousAssetIdGenerator;
        }
    }

    private sealed class TrackingForm : Form
    {
        public int DisposeCalls;

        protected override void Dispose(bool disposing)
        {
            if (disposing)
                DisposeCalls++;
            base.Dispose(disposing);
        }
    }

    private sealed class TrackingViewConfig : ViewConfig
    {
        public int DisposeCalls;

        protected override void Dispose(bool disposing)
        {
            if (!disposing)
                return;
            DisposeCalls++;
        }
    }

    private sealed class TrackingViewControls : ViewControls
    {
        public int DisposeCalls;
        public Exception ExceptionToThrow;

        protected override void Dispose(bool disposing)
        {
            if (!disposing)
                return;
            DisposeCalls++;
            if (ExceptionToThrow != null)
                throw ExceptionToThrow;
        }
    }

    private sealed class TrackingAboutBox : AboutBox
    {
        public int DisposeCalls;

        protected override void Dispose(bool disposing)
        {
            if (!disposing)
                return;
            DisposeCalls++;
        }
    }

    private sealed class TrackingUserTemplateManager : UserTemplateManager
    {
        public int DisposeCalls;

        protected override void Dispose(bool disposing)
        {
            if (!disposing)
                return;
            DisposeCalls++;
        }
    }

    private sealed class TrackingBuildISO : BuildISO
    {
        public int DisposeCalls;
        public Exception ExceptionToThrow;

        protected override void Dispose(bool disposing)
        {
            if (!disposing)
                return;
            DisposeCalls++;
            if (ExceptionToThrow != null)
                throw ExceptionToThrow;
        }
    }

    private sealed class TrackingAssetIDGenerator : AssetIDGenerator
    {
        public int DisposeCalls;

        protected override void Dispose(bool disposing)
        {
            if (!disposing)
                return;
            DisposeCalls++;
        }
    }
}
