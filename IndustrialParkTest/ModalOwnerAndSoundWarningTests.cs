using EvilHop.Assets;
using IndustrialPark;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using IndustrialPark.Assets;
using IndustrialPark.Randomizer;
using System;
using System.Buffers.Binary;
using System.Collections.Generic;
using System.ComponentModel;
using System.IO;
using System.Linq;
using System.Runtime.ExceptionServices;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading;
using System.Windows.Forms;
using Xunit;

namespace IndustrialParkTest;

public class ModalOwnerAndSoundWarningTests
{
    private sealed class StubWindow(IntPtr handle) : IWin32Window
    {
        public IntPtr Handle { get; } = handle;
    }

    private sealed class ThrowingWindow : IWin32Window
    {
        public IntPtr Handle => throw new ObjectDisposedException(nameof(ThrowingWindow));
    }

    private sealed class TestModalInternalEditor(IndustrialPark.Assets.Asset asset) : InternalEditor(asset, archiveEditor: null);

    #region ModalOwnerResolver

    [Fact]
    public void ModalOwnerResolver_PrefersLivePreferredOwner_ThenActiveForm_ThenMainForm_ThenNull()
    {
        var preferred = new StubWindow(new IntPtr(101));
        var active = new StubWindow(new IntPtr(202));
        var main = new StubWindow(new IntPtr(303));

        Assert.Same(preferred, ModalOwnerResolver.Resolve(preferred, () => active, () => main));
        Assert.Same(active, ModalOwnerResolver.Resolve(null, () => active, () => main));
        Assert.Same(main, ModalOwnerResolver.Resolve(null, () => null, () => main));
        Assert.Null(ModalOwnerResolver.Resolve(null, () => null, () => null));
    }

    [Fact]
    public void ModalOwnerResolver_SkipsDisposedForms_ZeroHandles_AndThrowingHandles()
    {
        RunOnSta(() =>
        {
            using var liveForm = new Form();
            var disposedForm = new Form();
            disposedForm.Dispose();

            var zeroHandle = new StubWindow(IntPtr.Zero);
            var throwingWindow = new ThrowingWindow();
            var liveFallback = new StubWindow(new IntPtr(404));

            Assert.True(ModalOwnerResolver.IsLiveOwner(liveForm));
            Assert.False(ModalOwnerResolver.IsLiveOwner(disposedForm));
            Assert.False(ModalOwnerResolver.IsLiveOwner(null));
            Assert.False(ModalOwnerResolver.IsLiveOwner(zeroHandle));
            Assert.False(ModalOwnerResolver.IsLiveOwner(throwingWindow));

            // Disposed preferred form falls back to live active form.
            Assert.Same(liveForm, ModalOwnerResolver.Resolve(disposedForm, () => liveForm, () => liveFallback));

            // Disposed preferred and zero-handle active fall back to live main window.
            Assert.Same(liveFallback, ModalOwnerResolver.Resolve(disposedForm, () => zeroHandle, () => liveFallback));

            // Throwing preferred and disposed active/main return null.
            Assert.Null(ModalOwnerResolver.Resolve(throwingWindow, () => disposedForm, () => disposedForm));

            // MessageBox.Show with a disposed Form owner falls back to a live owner via ModalOwnerResolver.
            IWin32Window capturedOwner = null;
            using (IndustrialPark.MessageBox.OverrideForTesting(
                (resolvedOwner, _, _, _, _, _) =>
                {
                    capturedOwner = resolvedOwner;
                    return DialogResult.OK;
                },
                preferred => ModalOwnerResolver.Resolve(preferred, () => liveForm, () => liveFallback)))
            {
                Assert.Equal(DialogResult.OK, IndustrialPark.MessageBox.Show(disposedForm, "disposed fallback"));
                Assert.Same(liveForm, capturedOwner);
            }
        });
    }

    [Fact]
    public void ModalOwnerResolver_UnwrapsDockedFormsAndNestedChildControls_ToLiveTopLevelHost()
    {
        RunOnSta(() =>
        {
            using var hostForm = new Form();
            var tabControl = new TabControl();
            var tabPage = new TabPage("Docked");
            using var dockedForm = new Form
            {
                TopLevel = false,
                FormBorderStyle = FormBorderStyle.None,
                Dock = DockStyle.Fill,
            };
            var innerPanel = new Panel();
            var nestedButton = new Button();

            innerPanel.Controls.Add(nestedButton);
            dockedForm.Controls.Add(innerPanel);
            tabPage.Controls.Add(dockedForm);
            tabControl.TabPages.Add(tabPage);
            hostForm.Controls.Add(tabControl);

            var activeFallback = new StubWindow(new IntPtr(501));
            var mainFallback = new StubWindow(new IntPtr(502));

            Assert.Same(hostForm, ModalOwnerResolver.Resolve(dockedForm, () => activeFallback, () => mainFallback));
            Assert.Same(hostForm, ModalOwnerResolver.Resolve(nestedButton, () => activeFallback, () => mainFallback));
            Assert.Same(hostForm, ModalOwnerResolver.Resolve(innerPanel, () => activeFallback, () => mainFallback));

            // Undocked top-level Form is retained directly.
            using var floatingForm = new Form();
            Assert.True(floatingForm.TopLevel);
            Assert.Same(floatingForm, ModalOwnerResolver.Resolve(floatingForm, () => activeFallback, () => mainFallback));

            // Hidden enclosing top-level host with a visible Owner unwraps to that visible Owner.
            using var visibleOwner = new Form { ShowInTaskbar = false };
            visibleOwner.Show();
            hostForm.Owner = visibleOwner;
            Assert.False(hostForm.Visible);
            Assert.Same(visibleOwner, ModalOwnerResolver.Resolve(dockedForm, () => activeFallback, () => mainFallback));
        });
    }

    [Fact]
    public void ModalOwnerResolver_RejectsUnparentedNonTopLevelControlsAndDisposedHost_WithOrderedFallback()
    {
        RunOnSta(() =>
        {
            using var unparentedDockedForm = new Form { TopLevel = false };
            using var unparentedPanel = new Panel();
            var activeFallback = new StubWindow(new IntPtr(601));
            var mainFallback = new StubWindow(new IntPtr(602));

            // Unparented TopLevel=false form falls back to active, then main, then null.
            Assert.Same(activeFallback, ModalOwnerResolver.Resolve(unparentedDockedForm, () => activeFallback, () => mainFallback));
            Assert.Same(mainFallback, ModalOwnerResolver.Resolve(unparentedDockedForm, () => null, () => mainFallback));
            Assert.Null(ModalOwnerResolver.Resolve(unparentedDockedForm, () => null, () => null));

            // Unparented non-Form control falls back identically.
            Assert.Same(activeFallback, ModalOwnerResolver.Resolve(unparentedPanel, () => activeFallback, () => mainFallback));
            Assert.Same(mainFallback, ModalOwnerResolver.Resolve(unparentedPanel, () => null, () => mainFallback));
            Assert.Null(ModalOwnerResolver.Resolve(unparentedPanel, () => null, () => null));

            // Non-top-level active candidate is also normalized/rejected and falls through to main.
            Assert.Same(mainFallback, ModalOwnerResolver.Resolve(null, () => unparentedDockedForm, () => mainFallback));
            Assert.Null(ModalOwnerResolver.Resolve(null, () => unparentedDockedForm, () => unparentedPanel));

            // Disposed host form causes docked child resolution to fall back cleanly.
            var disposedHost = new Form();
            var tabControl = new TabControl();
            var tabPage = new TabPage("Docked");
            var dockedForm = new Form { TopLevel = false };
            tabPage.Controls.Add(dockedForm);
            tabControl.TabPages.Add(tabPage);
            disposedHost.Controls.Add(tabControl);
            disposedHost.Dispose();

            Assert.Same(activeFallback, ModalOwnerResolver.Resolve(dockedForm, () => activeFallback, () => mainFallback));
            Assert.Same(mainFallback, ModalOwnerResolver.Resolve(dockedForm, () => null, () => mainFallback));
            Assert.Null(ModalOwnerResolver.Resolve(dockedForm, () => null, () => null));
        });
    }

    [Fact]
    public void ModalOwnerResolver_ShowDialog_AndInternalEditorShowModalDialog_RouteCommonDialogsThroughResolvedOwner()
    {
        RunOnSta(() =>
        {
            using var hostForm = new Form();
            var tabControl = new TabControl();
            var tabPage = new TabPage("DockedEditor");
            using var dockedEditor = new TestModalInternalEditor(new AssetTEXT("modal_owner_test"))
            {
                TopLevel = false,
                FormBorderStyle = FormBorderStyle.None,
                Dock = DockStyle.Fill,
                IsDocked = true,
            };
            tabPage.Controls.Add(dockedEditor);
            tabControl.TabPages.Add(tabPage);
            hostForm.Controls.Add(tabControl);

            using var unparentedDocked = new Form { TopLevel = false };
            var activeFallback = new StubWindow(new IntPtr(701));
            var mainFallback = new StubWindow(new IntPtr(702));
            IWin32Window currentActive = activeFallback;
            IWin32Window currentMain = mainFallback;

            var observedCalls = new List<(CommonDialog Dialog, IWin32Window Owner)>();

            using (ModalOwnerResolver.OverrideCommonDialogForTesting(
                (dialog, resolvedOwner) =>
                {
                    observedCalls.Add((dialog, resolvedOwner));
                    return DialogResult.OK;
                },
                preferred => ModalOwnerResolver.Resolve(preferred, () => currentActive, () => currentMain)))
            {
                Assert.Throws<ArgumentNullException>(() => ModalOwnerResolver.ShowDialog(null, hostForm));

                using var openFile = new OpenFileDialog();
                using var saveFile = new SaveFileDialog();
                using var folderBrowser = new FolderBrowserDialog();

                // Docked InternalEditor.ShowModalDialog unwraps to the live top-level hostForm.
                Assert.Equal(DialogResult.OK, dockedEditor.ShowModalDialog(openFile));
                Assert.Equal(DialogResult.OK, dockedEditor.ShowModalDialog(saveFile));
                Assert.Equal(DialogResult.OK, dockedEditor.ShowModalDialog(folderBrowser));

                // Unparented non-top-level owner falls back to active, then null when no fallback exists.
                Assert.Equal(DialogResult.OK, ModalOwnerResolver.ShowDialog(openFile, unparentedDocked));

                currentActive = null;
                currentMain = null;
                Assert.Equal(DialogResult.OK, ModalOwnerResolver.ShowDialog(saveFile, unparentedDocked));
                Assert.Equal(DialogResult.OK, ModalOwnerResolver.ShowDialog(folderBrowser));
            }

            Assert.Equal(6, observedCalls.Count);
            Assert.Same(hostForm, observedCalls[0].Owner);
            Assert.Same(hostForm, observedCalls[1].Owner);
            Assert.Same(hostForm, observedCalls[2].Owner);
            Assert.Same(activeFallback, observedCalls[3].Owner);
            Assert.Null(observedCalls[4].Owner);
            Assert.Null(observedCalls[5].Owner);
        });
    }

    [Fact]
    public void MessageBox_AllOverloads_ResolvePreferredActiveAndMainOwners_AndForwardArguments()
    {
        var preferred = new StubWindow(new IntPtr(101));
        var active = new StubWindow(new IntPtr(202));
        var main = new StubWindow(new IntPtr(303));
        var zeroHandle = new StubWindow(IntPtr.Zero);
        var throwingWindow = new ThrowingWindow();

        IWin32Window currentActive = active;
        IWin32Window currentMain = main;
        var calls = new List<(IWin32Window Owner, string Text, string Caption, MessageBoxButtons? Buttons, MessageBoxIcon? Icon, MessageBoxDefaultButton? DefaultButton)>();

        using (IndustrialPark.MessageBox.OverrideForTesting(
            (resolvedOwner, text, caption, buttons, icon, defaultButton) =>
            {
                calls.Add((resolvedOwner, text, caption, buttons, icon, defaultButton));
                return DialogResult.Yes;
            },
            owner => ModalOwnerResolver.Resolve(owner, () => currentActive, () => currentMain)))
        {
            // Ownerless overloads resolve active form when live.
            Assert.Equal(DialogResult.Yes, IndustrialPark.MessageBox.Show("t1"));
            Assert.Equal(DialogResult.Yes, IndustrialPark.MessageBox.Show("t2", "c2", MessageBoxButtons.YesNo));
            Assert.Equal(DialogResult.Yes, IndustrialPark.MessageBox.Show("t3", "c3", MessageBoxButtons.OKCancel, MessageBoxIcon.Warning));
            Assert.Equal(DialogResult.Yes, IndustrialPark.MessageBox.Show("t4", "c4", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button3));

            Assert.Equal(4, calls.Count);
            Assert.All(calls, c => Assert.Same(active, c.Owner));
            Assert.Equal(("t1", (string)null, (MessageBoxButtons?)null, (MessageBoxIcon?)null, (MessageBoxDefaultButton?)null), (calls[0].Text, calls[0].Caption, calls[0].Buttons, calls[0].Icon, calls[0].DefaultButton));
            Assert.Equal(("t2", "c2", (MessageBoxButtons?)MessageBoxButtons.YesNo, (MessageBoxIcon?)null, (MessageBoxDefaultButton?)null), (calls[1].Text, calls[1].Caption, calls[1].Buttons, calls[1].Icon, calls[1].DefaultButton));
            Assert.Equal(("t3", "c3", (MessageBoxButtons?)MessageBoxButtons.OKCancel, (MessageBoxIcon?)MessageBoxIcon.Warning, (MessageBoxDefaultButton?)null), (calls[2].Text, calls[2].Caption, calls[2].Buttons, calls[2].Icon, calls[2].DefaultButton));
            Assert.Equal(("t4", "c4", (MessageBoxButtons?)MessageBoxButtons.YesNoCancel, (MessageBoxIcon?)MessageBoxIcon.Question, (MessageBoxDefaultButton?)MessageBoxDefaultButton.Button3), (calls[3].Text, calls[3].Caption, calls[3].Buttons, calls[3].Icon, calls[3].DefaultButton));

            // Owned overloads prefer a live preferred owner over active and main.
            calls.Clear();
            IndustrialPark.MessageBox.Show(preferred, "o1");
            IndustrialPark.MessageBox.Show(preferred, "o2", "oc2", MessageBoxButtons.OK);
            IndustrialPark.MessageBox.Show(preferred, "o3", "oc3", MessageBoxButtons.YesNo, MessageBoxIcon.Error);
            IndustrialPark.MessageBox.Show(preferred, "o4", "oc4", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button2);
            Assert.Equal(4, calls.Count);
            Assert.All(calls, c => Assert.Same(preferred, c.Owner));

            // Dead/throwing/null preferred owners fall back to active, and when active is dead fall back to main.
            calls.Clear();
            IndustrialPark.MessageBox.Show(zeroHandle, "dead-preferred");
            IndustrialPark.MessageBox.Show(throwingWindow, "throwing-preferred", "cap", MessageBoxButtons.OK);
            Assert.Equal(2, calls.Count);
            Assert.All(calls, c => Assert.Same(active, c.Owner));

            calls.Clear();
            currentActive = throwingWindow;
            IndustrialPark.MessageBox.Show("fallback-main-1");
            IndustrialPark.MessageBox.Show(zeroHandle, "fallback-main-2", "cap", MessageBoxButtons.OK, MessageBoxIcon.Information);
            Assert.Equal(2, calls.Count);
            Assert.All(calls, c => Assert.Same(main, c.Owner));
        }
    }

    [Fact]
    public void MessageBox_AllOverloads_StartupNullOwnerFallback_DoesNotThrow()
    {
        var observedOwners = new List<IWin32Window>();
        var zeroHandle = new StubWindow(IntPtr.Zero);
        var throwingWindow = new ThrowingWindow();

        // Simulate startup before any Form.ActiveForm or Program.MainForm exists.
        using (IndustrialPark.MessageBox.OverrideForTesting(
            (resolvedOwner, _, _, _, _, _) =>
            {
                observedOwners.Add(resolvedOwner);
                return DialogResult.OK;
            },
            owner => ModalOwnerResolver.Resolve(owner, () => null, () => null)))
        {
            IndustrialPark.MessageBox.Show("startup1");
            IndustrialPark.MessageBox.Show(null, "startup2");
            IndustrialPark.MessageBox.Show("startup3", "Startup", MessageBoxButtons.OK);
            IndustrialPark.MessageBox.Show(zeroHandle, "startup4", "Startup", MessageBoxButtons.OK);
            IndustrialPark.MessageBox.Show("startup5", "Startup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            IndustrialPark.MessageBox.Show(throwingWindow, "startup6", "Startup", MessageBoxButtons.OK, MessageBoxIcon.Error);
            IndustrialPark.MessageBox.Show("startup7", "Startup", MessageBoxButtons.OK, MessageBoxIcon.Error, MessageBoxDefaultButton.Button1);
            IndustrialPark.MessageBox.Show(null, "startup8", "Startup", MessageBoxButtons.OK, MessageBoxIcon.Error, MessageBoxDefaultButton.Button1);
        }

        Assert.Equal(8, observedOwners.Count);
        Assert.All(observedOwners, Assert.Null);
    }

    [Fact]
    public void SharedPromptHosts_RouteNullOwnersThroughMessageBoxOwnerResolver()
    {
        var active = new StubWindow(new IntPtr(707));
        var capturedOwners = new List<IWin32Window>();

        using (IndustrialPark.MessageBox.OverrideForTesting(
            (resolvedOwner, _, _, _, _, _) =>
            {
                capturedOwners.Add(resolvedOwner);
                return DialogResult.Yes;
            },
            owner => ModalOwnerResolver.Resolve(owner, () => active, () => null)))
        {
            var updatePrompts = WinFormsUpdatePromptAdapter.CreateWinForms(owner: null);
            Assert.True(updatePrompts.Confirm("Update?", "Updater"));
            updatePrompts.ShowInfo("Up to date");
            updatePrompts.ShowError("Failed");

            WinFormsRandomizerHost.ShowErrorWithLiveOwner(owner: null, "Randomizer failed", "Error");
            WinFormsRandomizerHost.CreateDefaultDiagnosticMessageHandler(owner: null)("Diagnostic notice");
        }

        Assert.Equal(5, capturedOwners.Count);
        Assert.All(capturedOwners, owner => Assert.Same(active, owner));
    }

    [Fact]
    public void WinFormsArchivePromptService_ShowMessageAndConfirm_RouteResolvedOwnersAndForwardArguments()
    {
        var preferred = new StubWindow(new IntPtr(801));
        var active = new StubWindow(new IntPtr(802));
        var main = new StubWindow(new IntPtr(803));
        var calls = new List<(IWin32Window Owner, string Text, string Caption, MessageBoxButtons? Buttons, MessageBoxIcon? Icon)>();
        DialogResult nextResult = DialogResult.Yes;

        using (IndustrialPark.MessageBox.OverrideForTesting(
            (resolvedOwner, text, caption, buttons, icon, _) =>
            {
                calls.Add((resolvedOwner, text, caption, buttons, icon));
                return nextResult;
            },
            owner => ModalOwnerResolver.Resolve(owner, () => active, () => main)))
        {
            var livePrompts = new WinFormsArchiveHost.WinFormsArchivePromptService(() => preferred);
            livePrompts.ShowMessage("plain message");
            livePrompts.ShowMessage("warn message", "Warning", ArchivePromptIcon.Warning);
            Assert.True(livePrompts.Confirm("Continue?", "Confirm", ArchivePromptIcon.Question));

            nextResult = DialogResult.No;
            Assert.False(livePrompts.Confirm("Overwrite?", null, ArchivePromptIcon.Error));

            Assert.Equal(4, calls.Count);
            Assert.All(calls, c => Assert.Same(preferred, c.Owner));
            Assert.Equal(("plain message", (string)null, (MessageBoxButtons?)null, (MessageBoxIcon?)null), (calls[0].Text, calls[0].Caption, calls[0].Buttons, calls[0].Icon));
            Assert.Equal(("warn message", "Warning", (MessageBoxButtons?)MessageBoxButtons.OK, (MessageBoxIcon?)MessageBoxIcon.Warning), (calls[1].Text, calls[1].Caption, calls[1].Buttons, calls[1].Icon));
            Assert.Equal(("Continue?", "Confirm", (MessageBoxButtons?)MessageBoxButtons.YesNo, (MessageBoxIcon?)MessageBoxIcon.Question), (calls[2].Text, calls[2].Caption, calls[2].Buttons, calls[2].Icon));
            Assert.Equal(("Overwrite?", string.Empty, (MessageBoxButtons?)MessageBoxButtons.YesNo, (MessageBoxIcon?)MessageBoxIcon.Error), (calls[3].Text, calls[3].Caption, calls[3].Buttons, calls[3].Icon));

            // Null preferred owner falls back cleanly via ModalOwnerResolver without throwing.
            calls.Clear();
            IWin32Window currentActive = active;
            var fallbackPrompts = new WinFormsArchiveHost.WinFormsArchivePromptService(
                () => null,
                owner => ModalOwnerResolver.Resolve(owner, () => currentActive, () => main));

            fallbackPrompts.ShowMessage("fallback active");
            currentActive = null;
            fallbackPrompts.ShowMessage("fallback main", "Info", ArchivePromptIcon.Information);
            Assert.Equal(2, calls.Count);
            Assert.Same(active, calls[0].Owner);
            Assert.Same(main, calls[1].Owner);
        }
    }

    [Fact]
    public void WinFormsAssetServicesInitializer_ShowWarning_RoutesResolvedOwnerAndForwardsMessage()
    {
        var preferred = new StubWindow(new IntPtr(811));
        var active = new StubWindow(new IntPtr(812));
        var main = new StubWindow(new IntPtr(813));
        var calls = new List<(IWin32Window Owner, string Text, string Caption, MessageBoxButtons? Buttons, MessageBoxIcon? Icon)>();

        using (IndustrialPark.MessageBox.OverrideForTesting(
            (resolvedOwner, text, caption, buttons, icon, _) =>
            {
                calls.Add((resolvedOwner, text, caption, buttons, icon));
                return DialogResult.OK;
            },
            owner => ModalOwnerResolver.Resolve(owner, () => active, () => main)))
        {
            WinFormsAssetServicesInitializer.ShowWarning("asset warning", preferred);
            WinFormsAssetServicesInitializer.ShowWarning(
                "fallback active",
                preferredOwner: null,
                ownerResolver: owner => ModalOwnerResolver.Resolve(owner, () => active, () => main));
            WinFormsAssetServicesInitializer.ShowWarning(
                "fallback null",
                preferredOwner: null,
                ownerResolver: owner => ModalOwnerResolver.Resolve(owner, () => null, () => null));
        }

        Assert.Equal(3, calls.Count);
        Assert.Same(preferred, calls[0].Owner);
        Assert.Equal("asset warning", calls[0].Text);
        Assert.Null(calls[0].Caption);
        Assert.Null(calls[0].Buttons);
        Assert.Null(calls[0].Icon);

        Assert.Same(active, calls[1].Owner);
        Assert.Equal("fallback active", calls[1].Text);

        // When both preferred and resolver return null, MessageBox.OverrideForTesting's resolver supplies active.
        Assert.Same(active, calls[2].Owner);
        Assert.Equal("fallback null", calls[2].Text);
    }

    [Fact]
    public void ImportModelCoordinator_ShowImportError_RoutesResolvedOwnerAndForwardsErrorDetails()
    {
        var preferred = new StubWindow(new IntPtr(821));
        var active = new StubWindow(new IntPtr(822));
        var calls = new List<(IWin32Window Owner, string Text, string Caption, MessageBoxButtons? Buttons, MessageBoxIcon? Icon)>();

        using (IndustrialPark.MessageBox.OverrideForTesting(
            (resolvedOwner, text, caption, buttons, icon, _) =>
            {
                calls.Add((resolvedOwner, text, caption, buttons, icon));
                return DialogResult.OK;
            },
            owner => ModalOwnerResolver.Resolve(owner, () => active, () => null)))
        {
            ImportModelCoordinator.ShowImportError(preferred, "Model failed to import");
        }

        var call = Assert.Single(calls);
        Assert.Same(preferred, call.Owner);
        Assert.Equal("Model failed to import", call.Text);
        Assert.Equal("Error Importing Model", call.Caption);
        Assert.Equal(MessageBoxButtons.OK, call.Buttons);
        Assert.Equal(MessageBoxIcon.Error, call.Icon);
    }

    [Fact]
    public void MainForm_NotifyKeyBindConflict_RoutesExplicitFallbackAndDisposedOwners_AndRespectsDisplayError()
    {
        var explicitOwner = new StubWindow(new IntPtr(831));
        var mainOwner = new StubWindow(new IntPtr(832));
        var activeOwner = new StubWindow(new IntPtr(833));
        var zeroHandle = new StubWindow(IntPtr.Zero);
        var throwingOwner = new ThrowingWindow();
        var binding = new MainForm.KeyBinding(Keys.F1);
        IWin32Window currentActive = activeOwner;
        var calls = new List<(IWin32Window Owner, string Text, string Caption, MessageBoxButtons? Buttons, MessageBoxIcon? Icon)>();

        using (IndustrialPark.MessageBox.OverrideForTesting(
            (resolvedOwner, text, caption, buttons, icon, _) =>
            {
                calls.Add((resolvedOwner, text, caption, buttons, icon));
                return DialogResult.OK;
            },
            owner => ModalOwnerResolver.Resolve(owner, () => currentActive, () => null)))
        {
            // displayError: false suppresses the conflict dialog completely.
            MainForm.NotifyKeyBindConflict(binding, displayError: false, explicitOwner, mainOwner);
            Assert.Empty(calls);

            // Explicit live owner is preferred over fallback main owner.
            MainForm.NotifyKeyBindConflict(binding, displayError: true, explicitOwner, mainOwner);

            // Null errorOwner falls back to mainOwner.
            MainForm.NotifyKeyBindConflict(binding, displayError: true, errorOwner: null, mainOwner);

            // Dead/throwing errorOwner falls back to live mainOwner.
            MainForm.NotifyKeyBindConflict(binding, displayError: true, throwingOwner, mainOwner);
            MainForm.NotifyKeyBindConflict(binding, displayError: true, zeroHandle, mainOwner);

            // Dead errorOwner and dead mainOwner fall back via ModalOwnerResolver without throwing.
            MainForm.NotifyKeyBindConflict(binding, displayError: true, throwingOwner, zeroHandle);
            currentActive = null;
            MainForm.NotifyKeyBindConflict(binding, displayError: true, throwingOwner, zeroHandle);
        }

        Assert.Equal(6, calls.Count);
        Assert.Same(explicitOwner, calls[0].Owner);
        Assert.Contains("is already assigned and cannot be changed.", calls[0].Text);
        Assert.Equal("Key Binding Conflict", calls[0].Caption);
        Assert.Equal(MessageBoxButtons.OK, calls[0].Buttons);
        Assert.Equal(MessageBoxIcon.Warning, calls[0].Icon);

        Assert.Same(mainOwner, calls[1].Owner);
        Assert.Same(mainOwner, calls[2].Owner);
        Assert.Same(mainOwner, calls[3].Owner);
        Assert.Same(activeOwner, calls[4].Owner);
        Assert.Null(calls[5].Owner);

        // Verify a real disposed WinForms Form falls back cleanly on STA.
        RunOnSta(() =>
        {
            var disposedOwner = new Form();
            disposedOwner.Dispose();
            IWin32Window capturedOwner = null;

            using (IndustrialPark.MessageBox.OverrideForTesting(
                (resolvedOwner, _, _, _, _, _) =>
                {
                    capturedOwner = resolvedOwner;
                    return DialogResult.OK;
                },
                owner => ModalOwnerResolver.Resolve(owner, () => activeOwner, () => null)))
            {
                MainForm.NotifyKeyBindConflict(binding, displayError: true, disposedOwner, mainOwner);
                Assert.Same(mainOwner, capturedOwner);

                MainForm.NotifyKeyBindConflict(binding, displayError: true, disposedOwner, disposedOwner);
                Assert.Same(activeOwner, capturedOwner);
            }
        });
    }

    [Fact]
    public void AboutBox_TryOpenLink_ForwardsLiveOwner_FallsBackWhenDisposed_AndSkipsBlankUrls()
    {
        var liveOwner = new StubWindow(new IntPtr(841));
        var activeOwner = new StubWindow(new IntPtr(842));
        var throwingOwner = new ThrowingWindow();
        var zeroHandle = new StubWindow(IntPtr.Zero);
        IWin32Window currentActive = activeOwner;
        var calls = new List<(IWin32Window Owner, string Text, string Caption, MessageBoxButtons? Buttons, MessageBoxIcon? Icon)>();

        using (IndustrialPark.MessageBox.OverrideForTesting(
            (resolvedOwner, text, caption, buttons, icon, _) =>
            {
                calls.Add((resolvedOwner, text, caption, buttons, icon));
                return DialogResult.OK;
            },
            owner => ModalOwnerResolver.Resolve(owner, () => currentActive, () => null)))
        {
            // Blank/whitespace URLs are skipped without launching or showing an error.
            int launchCount = 0;
            Assert.False(AboutBox.TryOpenLink(null, liveOwner, _ => launchCount++));
            Assert.False(AboutBox.TryOpenLink("", liveOwner, _ => launchCount++));
            Assert.False(AboutBox.TryOpenLink("   ", liveOwner, _ => launchCount++));
            Assert.Equal(0, launchCount);
            Assert.Empty(calls);

            // Successful launch returns true without showing a dialog.
            string launchedUrl = null;
            Assert.True(AboutBox.TryOpenLink("https://example.com", liveOwner, url => launchedUrl = url));
            Assert.Equal("https://example.com", launchedUrl);
            Assert.Empty(calls);

            // Launch error with live owner forwards the live owner.
            Assert.False(AboutBox.TryOpenLink("https://example.com", liveOwner, _ => throw new Win32Exception("shell unavailable")));

            // Launch error with disposed/dead owner falls back via ModalOwnerResolver without throwing.
            Assert.False(AboutBox.TryOpenLink("https://example.com", throwingOwner, _ => throw new IOException("io failure")));
            currentActive = null;
            Assert.False(AboutBox.TryOpenLink("https://example.com", zeroHandle, _ => throw new UnauthorizedAccessException("denied")));
        }

        Assert.Equal(3, calls.Count);
        Assert.Same(liveOwner, calls[0].Owner);
        Assert.Equal("Failed to open link:\nshell unavailable", calls[0].Text);
        Assert.Equal("Error", calls[0].Caption);
        Assert.Equal(MessageBoxButtons.OK, calls[0].Buttons);
        Assert.Equal(MessageBoxIcon.Error, calls[0].Icon);

        Assert.Same(activeOwner, calls[1].Owner);
        Assert.Equal("Failed to open link:\nio failure", calls[1].Text);

        Assert.Null(calls[2].Owner);
        Assert.Equal("Failed to open link:\ndenied", calls[2].Text);

        // Verify a real disposed WinForms Form falls back cleanly on STA.
        RunOnSta(() =>
        {
            var disposedOwner = new Form();
            disposedOwner.Dispose();
            IWin32Window capturedOwner = null;

            using (IndustrialPark.MessageBox.OverrideForTesting(
                (resolvedOwner, _, _, _, _, _) =>
                {
                    capturedOwner = resolvedOwner;
                    return DialogResult.OK;
                },
                owner => ModalOwnerResolver.Resolve(owner, () => activeOwner, () => null)))
            {
                Assert.False(AboutBox.TryOpenLink("https://example.com", disposedOwner, _ => throw new Win32Exception("failed")));
                Assert.Same(activeOwner, capturedOwner);
            }
        });
    }

    [Fact]
    public void ArchiveEditorsSource_HasNoOwnerlessMessageBoxShowCalls()
    {
        string repoRoot = FindRepositoryRoot();
        string archiveEditorsDir = Path.Combine(repoRoot, "IndustrialPark", "ArchiveEditors");
        Assert.True(Directory.Exists(archiveEditorsDir), $"Expected directory to exist: {archiveEditorsDir}");

        var violations = new List<string>();
        int scannedFiles = 0;
        int totalCalls = 0;

        foreach (string file in Directory.EnumerateFiles(archiveEditorsDir, "*.cs", SearchOption.AllDirectories))
        {
            string relativePath = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
            if (IsBuildArtifactPath(relativePath))
                continue;

            scannedFiles++;
            string source = StripCSharpComments(File.ReadAllText(file));
            var (callCount, fileViolations) = FindOwnerlessMessageBoxShowViolations(source, relativePath);
            totalCalls += callCount;
            violations.AddRange(fileViolations);
        }

        Assert.True(scannedFiles > 0, "Source scan did not inspect any C# files in IndustrialPark/ArchiveEditors.");
        Assert.True(totalCalls > 0, "Source scan did not find any MessageBox.Show calls in IndustrialPark/ArchiveEditors.");
        Assert.True(violations.Count == 0, "Ownerless MessageBox.Show calls found in IndustrialPark/ArchiveEditors:\n" + string.Join("\n", violations));
    }

    [Fact]
    public void MainFormSource_HasNoOwnerlessMessageBoxShowCalls()
    {
        string repoRoot = FindRepositoryRoot();
        string mainFormDir = Path.Combine(repoRoot, "IndustrialPark", "MainForm");
        Assert.True(Directory.Exists(mainFormDir), $"Expected directory to exist: {mainFormDir}");

        var violations = new List<string>();
        int scannedFiles = 0;
        int totalCalls = 0;
        int allowlistedCalls = 0;

        bool IsAllowedMainFormOwnerlessCall(string relativePath, List<string> args)
        {
            if (string.Equals(relativePath, "IndustrialPark/MainForm/MainForm_Lifecycle.cs", StringComparison.OrdinalIgnoreCase) &&
                args.Count >= 2 &&
                args[0].Contains("Failed to start the update:", StringComparison.Ordinal) &&
                args[1].Contains("Update Error", StringComparison.Ordinal))
            {
                allowlistedCalls++;
                return true;
            }

            return false;
        }

        foreach (string file in Directory.EnumerateFiles(mainFormDir, "*.cs", SearchOption.AllDirectories))
        {
            string relativePath = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
            if (IsBuildArtifactPath(relativePath))
                continue;

            scannedFiles++;
            string source = StripCSharpComments(File.ReadAllText(file));
            var (callCount, fileViolations) = FindOwnerlessMessageBoxShowViolations(source, relativePath, IsAllowedMainFormOwnerlessCall);
            totalCalls += callCount;
            violations.AddRange(fileViolations);
        }

        Assert.True(scannedFiles > 0, "Source scan did not inspect any C# files in IndustrialPark/MainForm.");
        Assert.True(totalCalls > 0, "Source scan did not find any MessageBox.Show calls in IndustrialPark/MainForm.");
        Assert.Equal(1, allowlistedCalls);
        Assert.True(violations.Count == 0, "Ownerless MessageBox.Show calls found in IndustrialPark/MainForm:\n" + string.Join("\n", violations));
    }

    [Fact]
    public void ArchiveEditorsMessageBoxPolicyScanner_FlagsOwnerlessCallsAndAllowsOwnedCalls()
    {
        string sample = StripCSharpComments("""
            MessageBox.Show("only text");
            MessageBox.Show("text", "caption", MessageBoxButtons.OK);
            MessageBox.Show(
                "multi-line text",
                "caption",
                MessageBoxButtons.YesNo,
                MessageBoxIcon.Warning);
            MessageBox.Show("text", "caption", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button3);
            MessageBox.Show(null, "explicit null owner");

            MessageBox.Show(ModalOwnerResolver.Resolve(this), "owned 1");
            MessageBox.Show(this, "owned 2", "caption", MessageBoxButtons.OK);
            MessageBox.Show(ModalOwnerResolver.Resolve(mainForm), "owned 3", "caption", MessageBoxButtons.YesNo, ToMessageBoxIcon(icon));
            MessageBox.Show(this, "owned 4", "caption", MessageBoxButtons.YesNoCancel, MessageBoxIcon.Question, MessageBoxDefaultButton.Button3);
            """);

        var (callCount, violations) = FindOwnerlessMessageBoxShowViolations(sample, "Sample.cs");
        Assert.Equal(9, callCount);
        Assert.Equal(5, violations.Count);
    }

    private static readonly Regex MessageBoxShowCallRegex = new(@"\bMessageBox\s*\.\s*Show\s*\(", RegexOptions.Compiled);

    private static (int CallCount, List<string> Violations) FindOwnerlessMessageBoxShowViolations(
        string strippedSource,
        string relativePath,
        Func<string, List<string>, bool> isAllowedOwnerlessCall = null)
    {
        var violations = new List<string>();
        int callCount = 0;

        foreach (Match match in MessageBoxShowCallRegex.Matches(strippedSource))
        {
            callCount++;
            int openParenIndex = match.Index + match.Length - 1;
            int lineNumber = 1;
            for (int i = 0; i < match.Index; i++)
            {
                if (strippedSource[i] == '\n')
                    lineNumber++;
            }

            List<string> args = ParseTopLevelCallArguments(strippedSource, openParenIndex);
            bool isOwnerless = args.Count == 1
                || args.Count == 3
                || (args.Count is 4 or 5 && args[2].Contains("MessageBoxButtons", StringComparison.Ordinal))
                || (args.Count > 0 && string.Equals(args[0].Trim(), "null", StringComparison.Ordinal));

            if (isOwnerless && (isAllowedOwnerlessCall == null || !isAllowedOwnerlessCall(relativePath, args)))
                violations.Add($"{relativePath}:{lineNumber}: ownerless MessageBox.Show call");
        }

        return (callCount, violations);
    }

    private static List<string> ParseTopLevelCallArguments(string source, int openParenIndex)
    {
        var args = new List<string>();
        int depth = 0;
        int argStart = openParenIndex + 1;
        bool inString = false;
        bool inVerbatimString = false;
        bool inChar = false;

        for (int i = openParenIndex; i < source.Length; i++)
        {
            char c = source[i];
            char next = i + 1 < source.Length ? source[i + 1] : '\0';

            if (inVerbatimString)
            {
                if (c == '"')
                {
                    if (next == '"')
                        i++;
                    else
                        inVerbatimString = false;
                }
                continue;
            }

            if (inString)
            {
                if (c == '\\' && i + 1 < source.Length)
                    i++;
                else if (c == '"')
                    inString = false;
                continue;
            }

            if (inChar)
            {
                if (c == '\\' && i + 1 < source.Length)
                    i++;
                else if (c == '\'')
                    inChar = false;
                continue;
            }

            if (c == '@' && next == '"')
            {
                inVerbatimString = true;
                i++;
                continue;
            }

            if (c == '$' && next == '@' && i + 2 < source.Length && source[i + 2] == '"')
            {
                inVerbatimString = true;
                i += 2;
                continue;
            }

            if (c == '@' && next == '$' && i + 2 < source.Length && source[i + 2] == '"')
            {
                inVerbatimString = true;
                i += 2;
                continue;
            }

            if (c == '"')
            {
                inString = true;
                continue;
            }

            if (c == '\'')
            {
                inChar = true;
                continue;
            }

            if (c is '(' or '[' or '{')
            {
                depth++;
                continue;
            }

            if (c is ')' or ']' or '}')
            {
                depth--;
                if (depth == 0)
                {
                    string lastArg = source[argStart..i].Trim();
                    if (lastArg.Length > 0)
                        args.Add(lastArg);
                    break;
                }
                continue;
            }

            if (c == ',' && depth == 1)
            {
                args.Add(source[argStart..i].Trim());
                argStart = i + 1;
            }
        }

        return args;
    }

    [Fact]
    public void ProductionSource_HasNoOwnerlessShowDialogOrDirectSystemMessageBoxCalls()
    {
        string repoRoot = FindRepositoryRoot();
        string[] projectDirs =
        [
            Path.Combine(repoRoot, "IndustrialPark"),
            Path.Combine(repoRoot, "IndustrialParkRandomizer"),
        ];

        var ownerlessShowDialogRegex = new Regex(@"\.\s*ShowDialog\s*\(\s*\)", RegexOptions.Compiled);
        var directSystemMessageBoxRegex = new Regex(@"System\s*\.\s*Windows\s*\.\s*Forms\s*\.\s*MessageBox\s*\.\s*Show\b", RegexOptions.Compiled);
        string allowedMessageBoxFile = Path.GetFullPath(Path.Combine(repoRoot, "IndustrialPark", "Other", "MessageBox.cs"));

        var violations = new List<string>();
        int scannedFiles = 0;

        foreach (string projectDir in projectDirs)
        {
            Assert.True(Directory.Exists(projectDir), $"Expected project directory to exist: {projectDir}");

            foreach (string file in Directory.EnumerateFiles(projectDir, "*.cs", SearchOption.AllDirectories))
            {
                string relativePath = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
                if (IsBuildArtifactPath(relativePath))
                    continue;

                scannedFiles++;
                string source = StripCSharpComments(File.ReadAllText(file));
                string[] lines = source.Split('\n');

                bool isAllowedMessageBoxFile = string.Equals(Path.GetFullPath(file), allowedMessageBoxFile, StringComparison.OrdinalIgnoreCase);

                for (int i = 0; i < lines.Length; i++)
                {
                    if (!isAllowedMessageBoxFile && ownerlessShowDialogRegex.IsMatch(lines[i]))
                        violations.Add($"{relativePath}:{i + 1}: ownerless ShowDialog() call");

                    if (!isAllowedMessageBoxFile &&
                        directSystemMessageBoxRegex.IsMatch(lines[i]))
                    {
                        violations.Add($"{relativePath}:{i + 1}: direct System.Windows.Forms.MessageBox.Show call outside IndustrialPark/Other/MessageBox.cs");
                    }
                }
            }
        }

        Assert.True(scannedFiles > 0, "Source scan did not inspect any C# files.");
        Assert.True(violations.Count == 0, "Modal ownership policy violations found:\n" + string.Join("\n", violations));
    }

    [Fact]
    public void ArchiveEditorsSource_HasNoRawShowDialogThisCalls()
    {
        string repoRoot = FindRepositoryRoot();
        string archiveEditorsDir = Path.Combine(repoRoot, "IndustrialPark", "ArchiveEditors");
        Assert.True(Directory.Exists(archiveEditorsDir), $"Expected directory to exist: {archiveEditorsDir}");

        var violations = new List<string>();
        int scannedFiles = 0;
        int totalCalls = 0;

        foreach (string file in Directory.EnumerateFiles(archiveEditorsDir, "*.cs", SearchOption.AllDirectories))
        {
            string relativePath = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
            if (IsBuildArtifactPath(relativePath))
                continue;

            scannedFiles++;
            string source = StripCSharpComments(File.ReadAllText(file));
            var (callCount, fileViolations) = FindRawShowDialogThisViolations(source, relativePath);
            totalCalls += callCount;
            violations.AddRange(fileViolations);
        }

        Assert.True(scannedFiles > 0, "Source scan did not inspect any C# files in IndustrialPark/ArchiveEditors.");
        Assert.True(totalCalls > 0, "Source scan did not find any ShowDialog calls in IndustrialPark/ArchiveEditors.");
        Assert.True(violations.Count == 0, "Raw ShowDialog(this) calls found in IndustrialPark/ArchiveEditors (use ModalOwnerResolver.Resolve(this)):\n" + string.Join("\n", violations));
    }

    [Fact]
    public void MainFormSource_HasNoRawShowDialogThisCalls()
    {
        string repoRoot = FindRepositoryRoot();
        string mainFormDir = Path.Combine(repoRoot, "IndustrialPark", "MainForm");
        Assert.True(Directory.Exists(mainFormDir), $"Expected directory to exist: {mainFormDir}");

        var violations = new List<string>();
        int scannedFiles = 0;
        int totalCalls = 0;

        foreach (string file in Directory.EnumerateFiles(mainFormDir, "*.cs", SearchOption.AllDirectories))
        {
            string relativePath = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
            if (IsBuildArtifactPath(relativePath))
                continue;

            scannedFiles++;
            string source = StripCSharpComments(File.ReadAllText(file));
            var (callCount, fileViolations) = FindRawShowDialogThisViolations(source, relativePath);
            totalCalls += callCount;
            violations.AddRange(fileViolations);
        }

        Assert.True(scannedFiles > 0, "Source scan did not inspect any C# files in IndustrialPark/MainForm.");
        Assert.True(totalCalls > 0, "Source scan did not find any ShowDialog calls in IndustrialPark/MainForm.");
        Assert.True(violations.Count == 0, "Raw ShowDialog(this) calls found in IndustrialPark/MainForm (use ModalOwnerResolver.Resolve(this)):\n" + string.Join("\n", violations));
    }

    [Fact]
    public void AssetEditorsSource_HasNoRawShowDialogThisCalls()
    {
        string repoRoot = FindRepositoryRoot();
        string assetEditorsDir = Path.Combine(repoRoot, "IndustrialPark", "AssetEditors");
        Assert.True(Directory.Exists(assetEditorsDir), $"Expected directory to exist: {assetEditorsDir}");

        var violations = new List<string>();
        int scannedFiles = 0;
        int totalCalls = 0;

        foreach (string file in Directory.EnumerateFiles(assetEditorsDir, "*.cs", SearchOption.AllDirectories))
        {
            string relativePath = Path.GetRelativePath(repoRoot, file).Replace('\\', '/');
            if (IsBuildArtifactPath(relativePath))
                continue;

            scannedFiles++;
            string source = StripCSharpComments(File.ReadAllText(file));
            var (callCount, fileViolations) = FindRawShowDialogThisViolations(source, relativePath);
            totalCalls += callCount;
            violations.AddRange(fileViolations);
        }

        Assert.True(scannedFiles > 0, "Source scan did not inspect any C# files in IndustrialPark/AssetEditors.");
        Assert.True(totalCalls > 0, "Source scan did not find any ShowDialog calls in IndustrialPark/AssetEditors.");
        Assert.True(violations.Count == 0, "Raw ShowDialog(this) calls found in IndustrialPark/AssetEditors (use ShowModalDialog or ModalOwnerResolver.ShowDialog):\n" + string.Join("\n", violations));
    }

    [Fact]
    public void ArchiveEditorsShowDialogPolicyScanner_FlagsRawThisCallsAndAllowsResolvedCalls()
    {
        string sample = StripCSharpComments("""
            // dialog.ShowDialog(this);
            /* other.ShowDialog(this); */
            openFileDialog.ShowDialog(this);
            saveFileDialog.ShowDialog( this );
            renameLayer.ShowDialog(
                this);

            openFileDialog.ShowDialog(ModalOwnerResolver.Resolve(this));
            dialog.ShowDialog(ModalOwnerResolver.Resolve(owner));
            """);

        var (callCount, violations) = FindRawShowDialogThisViolations(sample, "Sample.cs");
        Assert.Equal(5, callCount);
        Assert.Equal(3, violations.Count);
    }

    private static readonly Regex ShowDialogCallRegex = new(@"\.\s*ShowDialog\s*\(", RegexOptions.Compiled);

    private static (int CallCount, List<string> Violations) FindRawShowDialogThisViolations(string strippedSource, string relativePath)
    {
        var violations = new List<string>();
        int callCount = 0;

        foreach (Match match in ShowDialogCallRegex.Matches(strippedSource))
        {
            callCount++;
            int openParenIndex = match.Index + match.Length - 1;
            int lineNumber = 1;
            for (int i = 0; i < match.Index; i++)
            {
                if (strippedSource[i] == '\n')
                    lineNumber++;
            }

            List<string> args = ParseTopLevelCallArguments(strippedSource, openParenIndex);
            if (args.Count == 1 && string.Equals(args[0].Trim(), "this", StringComparison.Ordinal))
                violations.Add($"{relativePath}:{lineNumber}: raw ShowDialog(this) call without ModalOwnerResolver.Resolve");
        }

        return (callCount, violations);
    }

    private static string FindRepositoryRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir != null)
        {
            if (File.Exists(Path.Combine(dir.FullName, "IndustrialPark.sln")))
                return dir.FullName;
            dir = dir.Parent;
        }

        throw new InvalidOperationException($"Could not locate IndustrialPark.sln above '{AppContext.BaseDirectory}'.");
    }

    private static bool IsBuildArtifactPath(string relativePath)
    {
        string[] segments = relativePath.Split('/');
        return segments.Any(segment =>
            segment.Equals("bin", StringComparison.OrdinalIgnoreCase) ||
            segment.Equals("obj", StringComparison.OrdinalIgnoreCase));
    }

    private static string StripCSharpComments(string source)
    {
        var sb = new StringBuilder(source.Length);
        bool inLineComment = false;
        bool inBlockComment = false;
        bool inString = false;
        bool inVerbatimString = false;
        bool inChar = false;

        for (int i = 0; i < source.Length; i++)
        {
            char c = source[i];
            char next = i + 1 < source.Length ? source[i + 1] : '\0';

            if (inLineComment)
            {
                if (c == '\n')
                {
                    inLineComment = false;
                    sb.Append('\n');
                }
                continue;
            }

            if (inBlockComment)
            {
                if (c == '*' && next == '/')
                {
                    inBlockComment = false;
                    i++;
                }
                else if (c == '\n')
                {
                    sb.Append('\n');
                }
                continue;
            }

            if (inVerbatimString)
            {
                sb.Append(c);
                if (c == '"')
                {
                    if (next == '"')
                    {
                        sb.Append(next);
                        i++;
                    }
                    else
                    {
                        inVerbatimString = false;
                    }
                }
                continue;
            }

            if (inString)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < source.Length)
                {
                    sb.Append(next);
                    i++;
                }
                else if (c == '"')
                {
                    inString = false;
                }
                continue;
            }

            if (inChar)
            {
                sb.Append(c);
                if (c == '\\' && i + 1 < source.Length)
                {
                    sb.Append(next);
                    i++;
                }
                else if (c == '\'')
                {
                    inChar = false;
                }
                continue;
            }

            if (c == '/' && next == '/')
            {
                inLineComment = true;
                i++;
                continue;
            }

            if (c == '/' && next == '*')
            {
                inBlockComment = true;
                i++;
                continue;
            }

            if (c == '@' && next == '"')
            {
                inVerbatimString = true;
                sb.Append(c);
                sb.Append(next);
                i++;
                continue;
            }

            if (c == '"')
            {
                inString = true;
                sb.Append(c);
                continue;
            }

            if (c == '\'')
            {
                inChar = true;
                sb.Append(c);
                continue;
            }

            sb.Append(c);
        }

        return sb.ToString();
    }

    #endregion

    #region Error Reporter Owner Routing

    [Fact]
    public void WinFormsByteArrayErrorReporter_RoutesResolvedOwnerAndErrorDetails()
    {
        var expectedOwner = new StubWindow(new IntPtr(505));
        IWin32Window capturedOwner = null;
        string capturedText = null;
        string capturedCaption = null;
        MessageBoxButtons capturedButtons = default;
        MessageBoxIcon capturedIcon = default;

        var reporter = new WinFormsByteArrayErrorReporter(
            resolveOwner: () => expectedOwner,
            showMessage: (owner, text, caption, buttons, icon) =>
            {
                capturedOwner = owner;
                capturedText = text;
                capturedCaption = caption;
                capturedButtons = buttons;
                capturedIcon = icon;
            });

        reporter.ReportError("Import Error", "Failed to read file", new InvalidOperationException("boom"));

        Assert.Same(expectedOwner, capturedOwner);
        Assert.Equal("Failed to read file", capturedText);
        Assert.Equal("Import Error", capturedCaption);
        Assert.Equal(MessageBoxButtons.OK, capturedButtons);
        Assert.Equal(MessageBoxIcon.Error, capturedIcon);
    }

    [Fact]
    public void WinFormsCollectionEditorErrorReporter_RoutesResolvedOwnerAndMessage()
    {
        var expectedOwner = new StubWindow(new IntPtr(606));
        IWin32Window capturedOwner = null;
        string capturedMessage = null;

        var reporter = new WinFormsCollectionEditorErrorReporter(
            resolveOwner: () => expectedOwner,
            showMessage: (owner, message) =>
            {
                capturedOwner = owner;
                capturedMessage = message;
            });

        reporter.ReportError("Unable to update collection: invalid entry");

        Assert.Same(expectedOwner, capturedOwner);
        Assert.Equal("Unable to update collection: invalid entry", capturedMessage);
    }

    #endregion

    #region SoundInfoPs2Wrapper Warning Decoupling

    [Fact]
    public void SoundInfoPs2Wrapper_StreamEdits_InvokeCallbackOnlyWhenStreamAndValidationPasses()
    {
        var entry = new EntrySoundInfo_PS2 { Version = 3, DataSize = 64 };
        var warnings = new List<string>();
        var wrapper = new SoundInfoPs2Wrapper(entry, new byte[80], isStream: true, warnings.Add);

        // Valid StartLoopBlock, EndLoopBlock, and IsLooped mutations each report the warning once.
        wrapper.EndLoopBlock = 3;
        wrapper.StartLoopBlock = 1;
        wrapper.IsLooped = false;
        wrapper.IsLooped = true;

        Assert.Equal(4, warnings.Count);
        Assert.All(warnings, msg => Assert.Equal(SoundInfoPs2Wrapper.StreamLoopWarningMessage, msg));
        Assert.True(wrapper.IsLooped);
        Assert.Equal(0, wrapper.StartLoopBlock);
        Assert.Equal(3, wrapper.EndLoopBlock);
    }

    [Fact]
    public void SoundInfoPs2Wrapper_NonStreamEdits_NeverInvokeWarningCallback()
    {
        var entry = new EntrySoundInfo_PS2 { Version = 3, DataSize = 64 };
        var warnings = new List<string>();
        var wrapper = new SoundInfoPs2Wrapper(entry, new byte[80], isStream: false, warnings.Add);

        wrapper.EndLoopBlock = 2;
        wrapper.StartLoopBlock = 1;
        wrapper.IsLooped = false;
        wrapper.IsLooped = true;

        Assert.Empty(warnings);
        Assert.True(wrapper.IsLooped);
    }

    [Fact]
    public void SoundInfoPs2Wrapper_StreamEdits_WithNullCallback_DoNotThrowOrBlock()
    {
        var entry = new EntrySoundInfo_PS2 { Version = 3, DataSize = 64 };
        var wrapper = new SoundInfoPs2Wrapper(entry, new byte[80], isStream: true);

        wrapper.EndLoopBlock = 3;
        wrapper.StartLoopBlock = 1;
        Assert.Equal(1, wrapper.StartLoopBlock);
        Assert.Equal(3, wrapper.EndLoopBlock);

        wrapper.IsLooped = false;
        Assert.False(wrapper.IsLooped);
        wrapper.IsLooped = true;
        Assert.True(wrapper.IsLooped);
    }

    [Fact]
    public void SoundInfoPs2Wrapper_StreamEdits_DoNotInvokeCallback_OnOutOfRangeOrShortDataGuards()
    {
        var entry = new EntrySoundInfo_PS2 { Version = 3, DataSize = 64 };
        var warnings = new List<string>();
        var wrapper = new SoundInfoPs2Wrapper(entry, new byte[80], isStream: true, warnings.Add);

        // Set a valid initial range so Start > End and End < Start guards can be exercised.
        wrapper.EndLoopBlock = 2;
        wrapper.StartLoopBlock = 1;
        warnings.Clear();

        Assert.Throws<ArgumentOutOfRangeException>(() => wrapper.StartLoopBlock = -1);
        Assert.Throws<ArgumentOutOfRangeException>(() => wrapper.StartLoopBlock = wrapper.NumBlocks);
        Assert.Throws<ArgumentOutOfRangeException>(() => wrapper.StartLoopBlock = 3);
        Assert.Throws<ArgumentOutOfRangeException>(() => wrapper.EndLoopBlock = 0);
        Assert.Throws<ArgumentOutOfRangeException>(() => wrapper.EndLoopBlock = wrapper.NumBlocks);
        Assert.Throws<ArgumentOutOfRangeException>(() => wrapper.EndLoopBlock = 0);
        Assert.Empty(warnings);

        // Short/null SoundData guards must return early without invoking callback.
        foreach (byte[] shortData in new byte[][] { null, [], new byte[15], new byte[16], new byte[31] })
        {
            var shortWrapper = new SoundInfoPs2Wrapper(entry, shortData, isStream: true, warnings.Add);
            shortWrapper.IsLooped = true;
            shortWrapper.IsLooped = false;
            Assert.Throws<ArgumentOutOfRangeException>(() => shortWrapper.StartLoopBlock = 0);
            Assert.Throws<ArgumentOutOfRangeException>(() => shortWrapper.EndLoopBlock = 1);
        }

        // 32 bytes -> NumBlocks == 1 (< 2): IsLooped = true guard must return early without invoking callback.
        var oneBlockWrapper = new SoundInfoPs2Wrapper(entry, new byte[32], isStream: true, warnings.Add);
        Assert.Equal(1, oneBlockWrapper.NumBlocks);
        oneBlockWrapper.IsLooped = true;
        Assert.False(oneBlockWrapper.IsLooped);
        Assert.Empty(warnings);
    }

    #endregion

    #region SoundEditorCoordinator.BuildDisplaySnapshot Callback Threading

    [Theory]
    [InlineData(true, AssetType.StreamingSound, true)]
    [InlineData(true, AssetType.Sound, false)]
    [InlineData(false, AssetType.StreamingSound, true)]
    [InlineData(false, AssetType.Sound, false)]
    public void SoundEditorCoordinator_BuildDisplaySnapshot_ThreadsStreamLoopWarningCallback(
        bool useEvilHop,
        AssetType assetType,
        bool expectWarning)
    {
        var archive = new Archive(
            Platform.PlayStation2,
            GameVersion.BFBB,
            new DateTime(2026, 1, 1, 0, 0, 0, DateTimeKind.Utc),
            "test",
            false,
            false,
            false,
            HeadlessArchiveHost.Instance);

        if (!useEvilHop)
        {
            int sndiLayer = archive.GetOrCreateLayerOfType(LayerType.SoundTable);
            var legacySndi = new AssetSNDI_PS2("sound_info");
            legacySndi.SetGame(GameVersion.BFBB);
            archive.AddNewAssetHost(AssetHost.FromLegacy(legacySndi, Platform.PlayStation2), sndiLayer);
        }

        int soundLayer = archive.GetOrCreateLayerOfType(LayerType.SRAM);
        byte[] rawVag = BuildSyntheticPs2Vag(payloadLength: 80);
        var sound = new AssetSound("ps2_warning_test", assetType, GameVersion.BFBB, Platform.PlayStation2, rawVag);
        archive.AddNewAsset(sound, soundLayer);
        archive.SoundManager.AddToSoundInfo(sound);

        AssetHost sndiHost = archive.TableManager.GetSNDIHost(create: false);
        Assert.NotNull(sndiHost);
        Assert.Equal(useEvilHop, sndiHost.IsEvilHopBacked);

        var warnings = new List<string>();
        var snapshot = SoundEditorCoordinator.BuildDisplaySnapshot(sndiHost, sound, warnings.Add);
        var wrapper = Assert.IsType<SoundInfoPs2Wrapper>(snapshot.SelectedObject);

        wrapper.IsLooped = true;
        wrapper.StartLoopBlock = 1;
        wrapper.EndLoopBlock = 3;

        if (expectWarning)
        {
            Assert.Equal(3, warnings.Count);
            Assert.All(warnings, msg => Assert.Equal(SoundInfoPs2Wrapper.StreamLoopWarningMessage, msg));
        }
        else
        {
            Assert.Empty(warnings);
        }

        // Also verify direct legacy Asset overload threads the callback.
        if (!useEvilHop)
        {
            var legacyWarnings = new List<string>();
            var legacySnapshot = SoundEditorCoordinator.BuildDisplaySnapshot(sndiHost.LegacyAsset, sound, legacyWarnings.Add);
            var legacyWrapper = Assert.IsType<SoundInfoPs2Wrapper>(legacySnapshot.SelectedObject);
            legacyWrapper.IsLooped = false;

            if (expectWarning)
            {
                Assert.Single(legacyWarnings);
                Assert.Equal(SoundInfoPs2Wrapper.StreamLoopWarningMessage, legacyWarnings[0]);
            }
            else
            {
                Assert.Empty(legacyWarnings);
            }
        }
    }

    private static byte[] BuildSyntheticPs2Vag(uint sampleRate = 22050, string trackName = "TEST_VAG", int payloadLength = 80)
    {
        byte[] body = new byte[payloadLength];
        for (int i = 16; i < body.Length; i++)
            body[i] = (byte)(i & 0xFF);

        byte[] header = new byte[0x30];
        header[0] = (byte)'V';
        header[1] = (byte)'A';
        header[2] = (byte)'G';
        header[3] = (byte)'p';
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(4, 4), 3u);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(12, 4), (uint)body.Length);
        BinaryPrimitives.WriteUInt32BigEndian(header.AsSpan(16, 4), sampleRate);
        byte[] nameBytes = Encoding.ASCII.GetBytes(trackName.PadRight(16, '\0'));
        Buffer.BlockCopy(nameBytes, 0, header, 32, 16);

        return [.. header, .. body];
    }

    private static void RunOnSta(Action action, TimeSpan? timeout = null)
    {
        ExceptionDispatchInfo captured = null;
        var thread = new Thread(() =>
        {
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.ThrowException, threadScope: true);
            try
            {
                action();
            }
            catch (Exception ex)
            {
                captured = ExceptionDispatchInfo.Capture(ex);
            }
        });
        thread.IsBackground = true;
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        Assert.True(thread.Join(timeout ?? TimeSpan.FromSeconds(30)), "STA test did not complete within timeout.");
        captured?.Throw();
    }

    #endregion
}
