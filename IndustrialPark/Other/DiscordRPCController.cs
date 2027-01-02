using DiscordRPC;
using DiscordRPC.Logging;
using IndustrialPark.ArchiveEditors;
using IndustrialPark.Archives;
using System;
using System.Collections.Generic;
using System.Linq;

namespace IndustrialPark.Other
{
    public static class DiscordRPCController
    {
        public static DiscordRpcClient client;

        public static System.Windows.Forms.Timer timer1;

        private static List<ArchiveEditor> _archiveEditors;

        internal static Func<List<ArchiveEditor>> ArchiveEditorsProvider { get; set; }

        public static List<ArchiveEditor> archiveEditors
        {
            get => _archiveEditors ?? (ArchiveEditorsProvider != null ? ArchiveEditorsProvider() : Program.ArchiveManager?.ArchiveEditors);
            set => _archiveEditors = value;
        }

        public static string currentArchiveEditor = string.Empty;

        public static bool alreadyIdling = false;

        public static Timestamps currentTimestamp = null;

        internal static Func<DiscordRpcClient> ClientFactory { get; set; }
        internal static bool AutoInitializeClient { get; set; } = true;
        internal static Action PollActiveWindowAction { get; set; }
        internal static Action<RichPresence> PresenceSender { get; set; }

        internal static void CleanupResources()
        {
            var existingTimer = timer1;
            timer1 = null;
            if (existingTimer != null)
            {
                try
                {
                    existingTimer.Tick -= timer1_Tick;
                    existingTimer.Stop();
                    existingTimer.Dispose();
                }
                catch { }
            }

            var existingClient = client;
            client = null;
            if (existingClient != null)
            {
                try
                {
                    existingClient.Dispose();
                }
                catch { }
            }

            currentArchiveEditor = string.Empty;
            alreadyIdling = false;
        }

        internal static void ToggleDiscordRichPresence(bool value)
        {
            if (value)
            {
                try
                {
                    Initialize();
                }
                catch { }
            }
            else
            {
                CleanupResources();
            }
        }

        public static void Initialize()
        {
            CleanupResources();

            timer1 = new System.Windows.Forms.Timer
            {
                Interval = 1000
            };
            timer1.Tick += timer1_Tick;

            // this application ID is assigned to Suprnova#0001 on Discord
            // it can be replaced with any other application ID as long as 
            // the name is "Industrial Park" and the image of the logo has 
            // the name of "icon"
            client = ClientFactory != null
                ? ClientFactory()
                : new DiscordRpcClient("734104261876514836")
                {
                    Logger = new ConsoleLogger() { Level = LogLevel.Warning }
                };
            if (AutoInitializeClient)
                client?.Initialize();
            timer1.Start();
            SetPresence(idling: true);
        }

        public static void SetPresence(ArchiveEditor archiveEditor = null, bool idling = false)
        {
            try
            {
                Action<RichPresence> sendPresence = PresenceSender;
                if (sendPresence == null)
                {
                    var activeClient = client;
                    if (activeClient == null)
                        return;
                    sendPresence = activeClient.SetPresence;
                }

                if (!idling)
                {
                    archiveEditor ??= FindFocusedArchiveEditor(archiveEditors);
                    if (archiveEditor == null || archiveEditor.IsDisposed || archiveEditor.Disposing)
                        return;

                    var archive = archiveEditor.archive;
                    if (archive == null)
                        return;

                    ExecuteSetPresence(
                        archiveEditor.Text,
                        archive,
                        archiveEditor.GetCurrentFilePath,
                        idling: false,
                        sendPresence);
                }
                else
                {
                    ExecuteSetPresence(
                        archiveText: null,
                        archive: null,
                        getCurrentFilePath: null,
                        idling: true,
                        sendPresence);
                }
            }
            catch
            {
            }
        }

        internal static void ExecuteSetPresence(
            string archiveText,
            Archive archive,
            Func<string> getCurrentFilePath,
            bool idling,
            Action<RichPresence> sendPresence)
        {
            if (sendPresence == null)
                return;

            try
            {
                string details = "Idling";
                string state, largeImageKey, largeImageText, game;
                state = largeImageKey = largeImageText = game = string.Empty;
                string smallImageKey = "icon";
                string smallImageText = $"Industrial Park {new IPversion().version}";

                string nextArchiveEditor;
                bool nextAlreadyIdling;
                Timestamps nextTimestamp;

                if (!idling)
                {
                    if (archive == null)
                        return;

                    string normalizedCurrentEditor = currentArchiveEditor ?? string.Empty;
                    string normalizedArchiveText = archiveText ?? string.Empty;

                    // no point updating if it wasn't changed
                    if (!alreadyIdling && normalizedCurrentEditor == normalizedArchiveText)
                        return;

                    nextAlreadyIdling = false;
                    nextArchiveEditor = normalizedArchiveText;
                    nextTimestamp = currentTimestamp;

                    // additionally checking to maintain timestamp if in same level but different file
                    if (alreadyIdling || currentTimestamp == null || !HasSameLevelPrefix(normalizedCurrentEditor, normalizedArchiveText))
                    {
                        nextTimestamp = Timestamps.Now;
                    }

                    game = GameHandler(archive, getCurrentFilePath);

                    switch (game)
                    {
                        case "Scooby":
                            largeImageText = "Scooby-Doo: Night of 100 Frights";
                            break;
                        case "BFBB":
                            largeImageText = "SpongeBob SquarePants: Battle for Bikini Bottom";
                            break;
                        case "TSSM":
                            largeImageText = "The SpongeBob SquarePants Movie Game";
                            break;
                        case "Incredibles":
                            largeImageText = "The Incredibles";
                            break;
                        case "ROTU":
                            largeImageText = "The Incredibles: Rise of the Underminer";
                            break;
                        case "Ratatouille":
                            largeImageText = "Ratatouille (Prototype)";
                            break;
                        case "Unknown":
                        default:
                            largeImageKey = smallImageKey;
                            largeImageText = smallImageText;
                            smallImageKey = "";
                            smallImageText = "";
                            break;
                    }

                    // uses "a" or "an" depending on the game's first char.
                    // (I = Incredibles, U = Unknown, RO = ROTU)
                    // If no match, it's OK to prefix with "a".
                    details = $"Editing {("IU".IndexOf(game.ElementAt(0)) >= 0 || game.StartsWith("RO") ? $"an {game}" : $"a {game}")} level";

                    state = FormatPresenceState(normalizedArchiveText, archive.Platform);
                }
                else
                {
                    if (alreadyIdling)
                        return;

                    nextArchiveEditor = string.Empty;
                    nextAlreadyIdling = true;
                    nextTimestamp = Timestamps.Now;
                    largeImageKey = smallImageKey;
                    largeImageText = smallImageText;
                    smallImageKey = "";
                    smallImageText = "";
                }

                sendPresence(new RichPresence()
                {
                    Details = details,
                    State = state,
                    Timestamps = nextTimestamp,
                    Assets = new DiscordRPC.Assets()
                    {
                        LargeImageKey = largeImageKey == "icon" ? largeImageKey : GetLargeImageKey(game),
                        LargeImageText = largeImageText,
                        SmallImageKey = smallImageKey,
                        SmallImageText = smallImageText
                    }
                });

                currentArchiveEditor = nextArchiveEditor;
                alreadyIdling = nextAlreadyIdling;
                currentTimestamp = nextTimestamp;
            }
            catch
            {
            }
        }

        private static bool HasSameLevelPrefix(string currentText, string nextText)
        {
            int currentPrefixLength = Math.Min(4, currentText.Length);
            int nextPrefixLength = Math.Min(4, nextText.Length);
            return currentPrefixLength == nextPrefixLength
                && string.Compare(currentText, 0, nextText, 0, currentPrefixLength, StringComparison.Ordinal) == 0;
        }

        public static string GetGameDisplayKey(GameVersion? game, int? gameConfigIniId = null) => game switch
        {
            GameVersion.N100F => "Scooby",
            GameVersion.BFBB => "BFBB",
            GameVersion.TSSM => "TSSM",
            GameVersion.ROTU => "ROTU",
            GameVersion.Ratatouille => "Ratatouille",
            GameVersion.Incredibles => gameConfigIniId switch
            {
                3 => "TSSM",
                4 => "Incredibles",
                _ => "Unknown",
            },
            _ => "Unknown",
        };

        public static string GetLargeImageKey(string gameDisplayKey) => gameDisplayKey switch
        {
            "Scooby" => "scooby",
            "BFBB" => "bfbb",
            "TSSM" => "tssm",
            "Incredibles" => "incredibles",
            "ROTU" => "rotu",
            "Ratatouille" => "ratatouille",
            _ => "icon",
        };

        public static string FormatPlatformLabel(Platform? platform) => platform switch
        {
            Platform.PlayStation2 => "PS2",
            Platform.GameCube => "GameCube",
            Platform.Xbox => "Xbox",
            _ => string.Empty,
        };

        public static string FormatPresenceState(string archiveText, Platform? platform)
        {
            var platformLabel = FormatPlatformLabel(platform);
            return string.IsNullOrEmpty(platformLabel) ? archiveText : $"{archiveText} - {platformLabel}";
        }

        private static string GameHandler(Archive archive, Func<string> getCurrentFilePath)
        {
            if (archive == null)
                return GetGameDisplayKey(null);

            GameVersion game = archive.Game;
            int? gameConfigIniId = game == GameVersion.Incredibles
                ? ArchiveEditor.GetGameFromGameConfigIni(getCurrentFilePath?.Invoke())
                : null;
            return GetGameDisplayKey(game, gameConfigIniId);
        }

        internal static void ExecuteTimerTick(
            Action stopTimer,
            Action pollActiveWindow,
            Func<bool> isTimerStillCurrent,
            Action startTimer)
        {
            stopTimer();
            try
            {
                pollActiveWindow();
            }
            catch
            {
            }
            finally
            {
                if (isTimerStillCurrent())
                {
                    try
                    {
                        startTimer();
                    }
                    catch (ObjectDisposedException)
                    {
                    }
                }
            }
        }

        internal static TEditor FindFocusedEditor<TEditor>(
            IEnumerable<TEditor> editors,
            Func<TEditor, bool> isUnavailable,
            Func<TEditor, bool> hasFocus)
            where TEditor : class
        {
            if (editors == null)
                return null;

            TEditor[] snapshot;
            try
            {
                snapshot = editors.ToArray();
            }
            catch (InvalidOperationException)
            {
                return null;
            }

            foreach (var editor in snapshot)
            {
                if (editor == null)
                    continue;

                try
                {
                    if (isUnavailable(editor))
                        continue;

                    if (hasFocus(editor))
                        return editor;
                }
                catch (ObjectDisposedException)
                {
                }
                catch (InvalidOperationException)
                {
                }
            }

            return null;
        }

        internal static ArchiveEditor FindFocusedArchiveEditor(IEnumerable<ArchiveEditor> editors) =>
            FindFocusedEditor(
                editors,
                static editor => editor.IsDisposed || editor.Disposing,
                static editor => editor.ContainsFocus);

        public static void timer1_Tick(object sender, EventArgs e)
        {
            // timer that elapses every second to check for active window updates
            // and adjust presence if needed
            var activeTimer = timer1;
            if (activeTimer == null)
                return;

            ExecuteTimerTick(
                activeTimer.Stop,
                PollActiveWindowAction ?? GetActiveWindow,
                () => ReferenceEquals(timer1, activeTimer),
                activeTimer.Start);
        }

        public static void GetActiveWindow()
        {
            var editors = archiveEditors;
            if (editors == null)
                return;

            ArchiveEditor[] snapshot;
            try
            {
                snapshot = editors.ToArray();
            }
            catch (InvalidOperationException)
            {
                return;
            }

            var activeEditor = FindFocusedArchiveEditor(snapshot);
            string activeEditorName = null;
            if (activeEditor != null)
            {
                try
                {
                    if (!activeEditor.IsDisposed && !activeEditor.Disposing)
                        activeEditorName = activeEditor.Text;
                }
                catch (ObjectDisposedException)
                {
                    return;
                }
                catch (InvalidOperationException)
                {
                    return;
                }
            }

            if (activeEditorName != null)
            {
                // ensures that it only updates to archives
                if (activeEditorName.EndsWith(".hip", StringComparison.InvariantCultureIgnoreCase) || activeEditorName.EndsWith(".hop", StringComparison.InvariantCultureIgnoreCase))
                {
                    SetPresence(activeEditor);
                }
            }
            else if (snapshot.Length == 0)
                SetPresence(idling: true);
        }
    }
}
