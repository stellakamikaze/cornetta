using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Media;
using System.Reflection;
using System.Threading.Tasks;
using System.Windows.Forms;
using Cornetta.Core;
using Microsoft.Win32;

namespace Cornetta.App
{
    /// <summary>
    /// Cornetta nell'area di notifica: menu, registrazione, pannelli, rilevamento chiamate, aggiornamenti.
    /// Porta di RecorderModel.swift e CornettaApp.swift. Tutto gira sul thread dell'interfaccia,
    /// tranne avvio e stop della cattura (Task.Run).
    /// </summary>
    internal sealed class TrayApp : ApplicationContext
    {
        private static readonly TimeSpan UpdateInterval = TimeSpan.FromHours(4);

        private readonly NotifyIcon tray;
        private readonly ContextMenuStrip menu = new ContextMenuStrip();
        private readonly Control invoker = new Control();
        private readonly Timer meterTimer = new Timer { Interval = 100 };
        private readonly Timer callTimer = new Timer { Interval = 2000 };
        private readonly Timer updateTimer = new Timer { Interval = (int)UpdateInterval.TotalMilliseconds };
        private readonly CallMonitor calls = new CallMonitor();
        private readonly UpdateService updates = new UpdateService();
        private readonly GlobalHotkey hotkey;

        private Recorder? recorder;
        private bool busy;
        private DateTime startedAt;
        private string? microphoneName;
        private string? message;
        private string? lastFile;
        private bool microphoneDenied;
        private bool callEndedSuggestion;
        private bool pollInFlight;
        /// <summary>La conversione dell'ultima registrazione fermata, finché non finisce.</summary>
        private Task<bool>? saving;
        private SilenceWatch? silenceWatch;

        private OverlayForm? overlay;
        private NoticeForm? notice;
        private Timer? noticeTimeout;
        private FeedbackForm? feedback;
        private string? pendingUpdateNotice;
        private bool installing;

        public TrayApp(bool firstRun)
        {
            invoker.CreateControl();
            // Prima del menu: BuildMenu legge hotkey.Registered.
            hotkey = new GlobalHotkey(Toggle);
            tray = new NotifyIcon { Icon = TrayIcons.Idle, Text = "Cornetta", ContextMenuStrip = menu, Visible = true };
            tray.MouseUp += (_, e) => { if (e.Button == MouseButtons.Left) ShowMenu(); };
            tray.BalloonTipClicked += (_, __) => RevealLastFile();
            menu.Opening += (_, e) => { BuildMenu(); e.Cancel = false; };
            BuildMenu();

            meterTimer.Tick += (_, __) => Tick();
            callTimer.Tick += (_, __) => PollCalls();
            callTimer.Start();
            updateTimer.Tick += async (_, __) => await CheckUpdates(manual: false);
            if (updates.IsAvailable) updateTimer.Start();
            // Spegnimento, disconnessione e sospensione: il file va chiuso prima, o resta illeggibile.
            SystemEvents.SessionEnding += OnSessionEnding;
            SystemEvents.PowerModeChanged += OnPowerModeChanged;

            // Un controllo all'avvio, oltre a quelli ogni 4 ore: chi apre l'app scopre subito la novità.
            var startupCheck = new Timer { Interval = 5000 };
            startupCheck.Tick += async (_, __) => { startupCheck.Stop(); startupCheck.Dispose(); await CheckUpdates(manual: false); };
            if (updates.IsAvailable) startupCheck.Start();

            if (firstRun)
            {
                tray.ShowBalloonTip(10_000, "Cornetta è pronta",
                    "La trovi qui, nell'area di notifica vicino all'orologio. Un clic sull'icona apre il menu.", ToolTipIcon.Info);
            }
            RecoverInterruptedRecordings();
        }

        /// <summary>
        /// Registrazioni interrotte da un crash, da Gestione attività o da uno spegnimento: le salva come il Mac.
        /// L'elenco si legge subito, prima che parta una registrazione nuova; la conversione gira in background.
        /// </summary>
        private async void RecoverInterruptedRecordings()
        {
            try
            {
                var leftovers = WorkingFiles.Leftovers(AppInfo.WorkingDirectory);
                if (leftovers.Length == 0) return;
                List<string> saved = await Task.Run(() => RecordingFiles.Recover(leftovers, AppInfo.RecordingsDirectory));
                if (saved.Count == 0) return;
                string name = saved[saved.Count - 1];
                lastFile = Path.Combine(AppInfo.RecordingsDirectory, name);
                message = "Recuperata una registrazione interrotta: " + name;
                tray.ShowBalloonTip(8000, "Registrazione recuperata",
                    (saved.Count == 1 ? name : saved.Count + " registrazioni interrotte") + "\nUn clic qui per vederla nella cartella.", ToolTipIcon.Info);
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Recupero delle registrazioni interrotte: " + ex.Message);
            }
        }

        private bool IsRecording => recorder != null;

        private string ElapsedText => TimeText.Elapsed(IsRecording ? DateTime.UtcNow - startedAt : TimeSpan.Zero);

        // MARK: - Menu

        private void ShowMenu()
        {
            // NotifyIcon apre il menu solo col tasto destro: col sinistro si usa lo stesso metodo interno.
            var method = typeof(NotifyIcon).GetMethod("ShowContextMenu", BindingFlags.Instance | BindingFlags.NonPublic);
            method?.Invoke(tray, null);
        }

        private void BuildMenu()
        {
            menu.Items.Clear();
            string? version = updates.AvailableVersion;
            if (version != null)
            {
                Add("Installa l'aggiornamento a Cornetta " + version + "…", () => InstallUpdate());
                menu.Items.Add(new ToolStripSeparator());
            }
            var toggle = Add(IsRecording ? "Ferma registrazione" : "Avvia registrazione", Toggle);
            if (hotkey.Registered) toggle.ShortcutKeyDisplayString = "Ctrl+Alt+R";
            toggle.Enabled = !busy;
            if (IsRecording)
            {
                Info("In registrazione · " + ElapsedText);
                Info("Microfono: " + (microphoneName ?? "nessuno"));
            }
            if (message != null) Info(message);
            if (microphoneDenied)
            {
                Add("Apri le impostazioni del microfono…", () => OpenSettings("ms-settings:privacy-microphone"));
            }
            menu.Items.Add(new ToolStripSeparator());
            Add("Apri cartella registrazioni", OpenFolder);
            if (lastFile != null) Add("Mostra l'ultima registrazione", RevealLastFile);
            menu.Items.Add(new ToolStripSeparator());
            if (AppInfo.HasService) Add("Invia un feedback…", OpenFeedback);
            var overlayItem = Add("Mostra il pannello durante la registrazione", () =>
            {
                Settings.ShowOverlay = !Settings.ShowOverlay;
                RefreshOverlay();
            });
            overlayItem.Checked = Settings.ShowOverlay;
            var proposeItem = Add("Proponi di registrare quando inizia una chiamata", () => Settings.ProposeOnCall = !Settings.ProposeOnCall);
            proposeItem.Checked = Settings.ProposeOnCall;
            if (AppInfo.HasService)
            {
                var telemetryItem = Add("Invia dati di funzionamento", () => Telemetry.IsEnabled = !Telemetry.IsEnabled);
                telemetryItem.Checked = Telemetry.IsEnabled;
            }
            if (updates.IsAvailable) Add("Controlla aggiornamenti…", async () => await CheckUpdates(manual: true));
            menu.Items.Add(new ToolStripSeparator());
            Info("Cornetta " + AppInfo.Version);
            Add("Esci da Cornetta", Quit);
        }

        private ToolStripMenuItem Add(string text, Action action)
        {
            var item = new ToolStripMenuItem(text);
            item.Click += (_, __) => action();
            menu.Items.Add(item);
            return item;
        }

        private void Info(string text)
        {
            menu.Items.Add(new ToolStripMenuItem(text) { Enabled = false });
        }

        private void UpdateTrayIcon()
        {
            if (IsRecording)
            {
                tray.Icon = TrayIcons.Recording;
                SetTrayText("Cornetta · In registrazione " + ElapsedText);
            }
            else if (updates.AvailableVersion != null)
            {
                tray.Icon = TrayIcons.Update;
                SetTrayText("Cornetta · Aggiornamento disponibile");
            }
            else
            {
                tray.Icon = TrayIcons.Idle;
                SetTrayText("Cornetta");
            }
        }

        private void SetTrayText(string text)
        {
            // NotifyIcon accetta al massimo 63 caratteri.
            tray.Text = text.Length > 63 ? text.Substring(0, 63) : text;
        }

        // MARK: - Registrazione

        private void Toggle()
        {
            if (busy) return;
            if (IsRecording) _ = Stop(); else _ = Start();
        }

        private async Task Start()
        {
            if (IsRecording || busy) return;
            if (installing)
            {
                // L'aggiornamento riavvia l'app: una registrazione partita adesso verrebbe troncata.
                tray.ShowBalloonTip(5000, "Cornetta", "Sto installando l'aggiornamento: fra pochi secondi puoi registrare.", ToolTipIcon.Info);
                return;
            }
            busy = true;
            message = null;
            CloseNotice();
            Diagnostics.Log("Avvio richiesto");
            bool micAllowed = MicrophonePrivacy.IsAllowed();
            Diagnostics.Log("Permesso microfono: " + (micAllowed ? "true" : "false"));
            microphoneDenied = !micAllowed;
            // Un nome occupato anche da un WAV ancora in «In corso» (salvataggio fallito, recupero in corso): il nuovo lo azzererebbe.
            string path = FileNaming.RecordingPath(AppInfo.RecordingsDirectory, DateTime.Now,
                p => File.Exists(p) || File.Exists(WorkingFiles.PathFor(AppInfo.WorkingDirectory, p)), RecordingFiles.Extension);
            var newRecorder = new Recorder(path);
            newRecorder.MicrophoneChanged += name => invoker.BeginInvoke(new Action(() => { microphoneName = name; Tick(); }));
            newRecorder.Failure += text => invoker.BeginInvoke(new Action(() => HandleFailure(newRecorder, text)));
            try
            {
                await Task.Run(() => newRecorder.Start(micAllowed));
            }
            catch (Exception ex)
            {
                Telemetry.Send("registrazione", "errore", TelemetryPayload.ErrorCode(ex, "avvio"));
                Diagnostics.Log("Avvio non riuscito: " + ex.Message);
                message = ex is InvalidOperationException ? ex.Message : "Non riesco ad avviare la registrazione: " + ex.Message;
                busy = false;
                tray.ShowBalloonTip(8000, "Cornetta", message, ToolTipIcon.Warning);
                return;
            }
            recorder = newRecorder;
            busy = false;
            microphoneName = newRecorder.MicrophoneName;
            if (!micAllowed)
            {
                message = "Microfono non autorizzato: registro solo l'audio della chiamata.";
            }
            else if (newRecorder.MicrophoneName == null)
            {
                message = "Nessun microfono trovato: registro solo l'audio della chiamata.";
            }
            else if (newRecorder.OutputName == null)
            {
                message = "Nessuna uscita audio trovata: registro solo il microfono.";
            }
            startedAt = DateTime.UtcNow;
            callEndedSuggestion = false;
            calls.RecordingStarted(DateTime.UtcNow);
            silenceWatch = new SilenceWatch();
            silenceWatch.NoteCallApps(calls.CurrentApps.Count);
            meterTimer.Start();
            RefreshOverlay();
            UpdateTrayIcon();
            if (message != null) tray.ShowBalloonTip(6000, "Cornetta", message, ToolTipIcon.Warning);
        }

        /// <summary>
        /// Chiude subito il WAV di lavoro e libera l'interfaccia: la conversione in AAC (decine di secondi per una chiamata
        /// lunga) gira dopo, in background, e intanto si può già registrare la chiamata successiva.
        /// </summary>
        private async Task Stop()
        {
            var current = recorder;
            if (current == null || busy) return;
            busy = true;
            RecordingStats? stats = null;
            try
            {
                stats = await Task.Run(() => current.StopWithoutSaving());
                Diagnostics.Log("Stop: " + Diagnostics.F(stats.Seconds, 2) + " s scritti, "
                    + Diagnostics.F((DateTime.UtcNow - startedAt).TotalSeconds, 2) + " s dall'avvio, riavvii " + current.RestartCount
                    + ", guadagno voce " + Diagnostics.F(current.MicGain, 1));
            }
            catch (Exception ex)
            {
                Telemetry.Send("registrazione", "errore", TelemetryPayload.ErrorCode(ex, "stop"));
                Diagnostics.Log("Stop non riuscito: " + ex.Message);
            }
            finally
            {
                busy = false;
            }
            Finish();
            message = "Salvo " + Path.GetFileName(current.OutputPath) + "…";
            // File.Exists fuori dal thread dell'interfaccia: la cartella può stare su un disco di rete o su OneDrive.
            var save = Task.Run(() => current.SaveRecording());
            saving = save;
            _ = save.ContinueWith(t => OnUi(() => SaveFinished(current, t, stats)));
        }

        private void SaveFinished(Recorder current, Task<bool> save, RecordingStats? stats)
        {
            if (saving == save) saving = null;
            bool saved = save.Status == TaskStatus.RanToCompletion && save.Result;
            if (stats != null)
            {
                if (current.SaveError != null)
                    Telemetry.Send("registrazione", "errore", TelemetryPayload.ErrorCode(current.SaveError, "salvataggio"), stats.Seconds);
                else
                    Telemetry.Send("registrazione", "ok", seconds: stats.Seconds);
            }
            if (saved) lastFile = current.OutputPath;
            // Una registrazione nuova partita nel frattempo tiene il suo stato: niente messaggio né avviso sopra la chiamata.
            if (IsRecording || busy) return;
            if (saved)
            {
                message = "Salvata: " + Path.GetFileName(current.OutputPath);
                tray.ShowBalloonTip(6000, "Registrazione salvata", Path.GetFileName(current.OutputPath) + "\nUn clic qui per vederla nella cartella.", ToolTipIcon.Info);
            }
            else
            {
                message = NotSavedMessage;
                tray.ShowBalloonTip(8000, "Cornetta", NotSavedMessage, ToolTipIcon.Warning);
            }
            if (pendingUpdateNotice != null)
            {
                string version = pendingUpdateNotice;
                pendingUpdateNotice = null;
                AnnounceUpdate(version);
            }
        }

        private void HandleFailure(Recorder failed, string text)
        {
            if (recorder != failed) return;
            Telemetry.Send("registrazione", "errore", "interrotta", (DateTime.UtcNow - startedAt).TotalSeconds);
            lastFile = failed.OutputPath;
            Finish();
            message = text;
            tray.ShowBalloonTip(8000, "Cornetta", text, ToolTipIcon.Error);
        }

        private void Finish()
        {
            meterTimer.Stop();
            recorder = null;
            silenceWatch = null;
            callEndedSuggestion = false;
            if (notice?.Kind == "silence") CloseNotice();
            RefreshOverlay();
            UpdateTrayIcon();
        }

        private void Tick()
        {
            if (!IsRecording) return;
            var levels = recorder!.Meter?.Levels ?? (0f, 0f);
            overlay?.UpdateState(ElapsedText, levels.Mic, levels.System, microphoneName, callEndedSuggestion);
            if (DateTime.UtcNow.Millisecond < 100) UpdateTrayIcon();
            CheckOthersAudio();
        }

        /// <summary>La voce degli altri non arriva (vedi SilenceWatch): avviso una volta, oppure solo una riga nel log.</summary>
        private void CheckOthersAudio()
        {
            var current = recorder!;
            var stats = current.Stats;
            if (stats == null || silenceWatch == null) return;
            switch (silenceWatch.Check(stats))
            {
                case SilenceAlert.OthersMuted:
                    Diagnostics.Log("Avviso: audio di sistema muto durante una chiamata");
                    ShowOthersMutedNotice(current.GeneralOutputName != null ? current.OutputName + " e " + current.GeneralOutputName : current.OutputName);
                    break;
                case SilenceAlert.LongSilence:
                    Diagnostics.Log("Audio di sistema a zero da oltre " + SilenceWatch.LongSilenceSeconds + " s durante una chiamata");
                    break;
            }
        }

        // MARK: - Pannello di registrazione

        private void RefreshOverlay()
        {
            if (IsRecording && Settings.ShowOverlay)
            {
                if (overlay == null || overlay.IsDisposed)
                {
                    overlay = new OverlayForm();
                    overlay.StopClicked += () => _ = Stop();
                    overlay.FeedbackClicked += OpenFeedback;
                    overlay.ContinueClicked += DismissCallEnded;
                }
                Tick();
                overlay.ShowPanel();
            }
            else
            {
                overlay?.Hide();
            }
        }

        private void DismissCallEnded()
        {
            callEndedSuggestion = false;
            calls.DismissCallEnded();
            Tick();
        }

        // MARK: - Chiamate

        private async void PollCalls()
        {
            // Sessioni audio e processi si leggono fuori dal thread dell'interfaccia: un dispositivo lento non blocca menu e scorciatoia.
            if (pollInFlight) return;
            pollInFlight = true;
            List<CallApp> apps;
            try { apps = await Task.Run(() => CallDetector.CallApps(MicrophoneUsage.Read())); }
            finally { pollInFlight = false; }
            bool noticeOpen = notice != null;
            var result = calls.Poll(DateTime.UtcNow, apps, IsRecording, Settings.ProposeOnCall, noticeOpen, notice?.Kind == "call");

            if (IsRecording)
            {
                silenceWatch?.NoteCallApps(apps.Count);
                if (result.CallResumed)
                {
                    callEndedSuggestion = false;
                    if (notice?.Kind == "ended") CloseNotice();
                    Tick();
                }
                if (result.CallEnded)
                {
                    callEndedSuggestion = true;
                    if (!Settings.ShowOverlay) ShowCallEndedNotice();
                    Tick();
                }
                return;
            }

            if (result.CloseCallNotice) CloseNotice();
            if (result.PromptApp != null) ShowCallNotice(result.PromptApp);
        }

        private void ShowCallNotice(string appName)
        {
            Diagnostics.Log("Chiamata rilevata: " + appName);
            ShowNotice(new NoticeForm("call", "", Theme.Red,
                "Chiamata in corso su " + appName,
                "Vuoi registrarla? Registro la tua voce e quella delle altre persone in un file.",
                "Registra", "Non ora",
                () => { CloseNotice(); _ = Start(); },
                CloseNotice));
            // Se nessuno risponde, l'avviso sparisce da solo dopo 30 secondi.
            noticeTimeout = new Timer { Interval = 30_000 };
            noticeTimeout.Tick += (_, __) => { if (notice?.Kind == "call") CloseNotice(); };
            noticeTimeout.Start();
        }

        private void ShowCallEndedNotice()
        {
            ShowNotice(new NoticeForm("ended", "", Theme.Orange,
                "La chiamata sembra finita",
                "Cornetta sta ancora registrando.",
                "Ferma e salva", "Continua",
                () => { CloseNotice(); _ = Stop(); },
                () => { CloseNotice(); DismissCallEnded(); }));
        }

        private void ShowOthersMutedNotice(string? outputs)
        {
            SystemSounds.Exclamation.Play();
            ShowNotice(new NoticeForm("silence", "\uE7BA", Theme.Orange,
                "Non sento la voce degli altri",
                "La chiamata è in corso, ma da " + (outputs ?? "l'uscita audio") + " non arriva niente. Controlla quale uscita usa l'app della chiamata.",
                "Apri impostazioni audio", "Chiudi",
                () => { CloseNotice(); OpenSettings("ms-settings:sound"); },
                CloseNotice));
        }

        // MARK: - Aggiornamenti

        private async Task CheckUpdates(bool manual)
        {
            // Durante l'installazione un controllo potrebbe cambiare l'aggiornamento scelto: si salta.
            if (installing) return;
            var result = await updates.CheckAsync();
            UpdateTrayIcon();
            switch (result)
            {
                case UpdateCheck.Found:
                    AnnounceUpdate(updates.AvailableVersion!);
                    break;
                case UpdateCheck.UpToDate when manual:
                    tray.ShowBalloonTip(5000, "Cornetta", "Hai già la versione più recente (" + AppInfo.Version + ").", ToolTipIcon.Info);
                    break;
                case UpdateCheck.NotInstalled when manual:
                    tray.ShowBalloonTip(5000, "Cornetta", "Gli aggiornamenti funzionano solo nella versione installata con CornettaSetup.exe.", ToolTipIcon.Info);
                    break;
                case UpdateCheck.Failed when manual:
                    tray.ShowBalloonTip(5000, "Cornetta", "Non riesco a controllare gli aggiornamenti. Controlla la connessione e riprova.", ToolTipIcon.Warning);
                    break;
            }
        }

        private void AnnounceUpdate(string version)
        {
            // Durante una registrazione l'avviso aspetta lo stop: niente distrazioni in chiamata.
            if (IsRecording)
            {
                pendingUpdateNotice = version;
                return;
            }
            if (notice?.Kind == "update" || installing) return;
            ShowNotice(new NoticeForm("update", "", Theme.Blue,
                "Aggiornamento disponibile",
                "È pronta Cornetta " + version + ". L'installazione richiede pochi secondi e l'app si riapre da sola.",
                "Aggiorna ora", "Più tardi",
                () => { CloseNotice(); InstallUpdate(); },
                CloseNotice));
            SystemSounds.Asterisk.Play();
        }

        private async void InstallUpdate()
        {
            if (installing) return;
            if (IsRecording)
            {
                // Non si interrompe una chiamata: l'avviso torna appena la registrazione finisce.
                pendingUpdateNotice = updates.AvailableVersion;
                tray.ShowBalloonTip(5000, "Cornetta", "L'aggiornamento parte quando fermi la registrazione.", ToolTipIcon.Info);
                return;
            }
            installing = true;
            SetTrayText("Cornetta · Scarico l'aggiornamento…");
            try
            {
                // L'aggiornamento riavvia l'app: la conversione appena partita finisce prima.
                if (saving != null) await saving;
                await updates.InstallAsync(
                    percent => invoker.BeginInvoke(new Action(() => SetTrayText("Cornetta · Aggiornamento " + percent + "%"))),
                    () => { tray.Visible = false; });
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Aggiornamento non riuscito: " + ex.Message);
                tray.Visible = true;
                tray.ShowBalloonTip(8000, "Cornetta", "L'aggiornamento non è riuscito. Riprova più tardi.", ToolTipIcon.Warning);
            }
            installing = false;
            UpdateTrayIcon();
        }

        // MARK: - Avvisi

        private void ShowNotice(NoticeForm form)
        {
            CloseNotice();
            notice = form;
            notice.ShowPanel();
        }

        private void CloseNotice()
        {
            noticeTimeout?.Stop();
            noticeTimeout?.Dispose();
            noticeTimeout = null;
            if (notice != null)
            {
                notice.Close();
                notice.Dispose();
                notice = null;
            }
        }

        // MARK: - Feedback

        private void OpenFeedback()
        {
            if (feedback != null && !feedback.IsDisposed)
            {
                feedback.Activate();
                return;
            }
            feedback = new FeedbackForm(microphoneName);
            feedback.FormClosed += (_, __) => feedback = null;
            feedback.Show();
            feedback.Activate();
        }

        // MARK: - Esplora file

        private void OpenFolder()
        {
            string folder = AppInfo.RecordingsDirectory;
            try
            {
                Directory.CreateDirectory(folder);
                Process.Start(new ProcessStartInfo("explorer.exe", "\"" + folder + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Cartella non aperta: " + ex.Message);
            }
        }

        private void RevealLastFile()
        {
            if (lastFile == null || !File.Exists(lastFile)) return;
            try
            {
                Process.Start(new ProcessStartInfo("explorer.exe", "/select,\"" + lastFile + "\"") { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Diagnostics.Log("File non mostrato: " + ex.Message);
            }
        }

        private void OpenSettings(string uri)
        {
            try
            {
                Process.Start(new ProcessStartInfo(uri) { UseShellExecute = true });
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Impostazioni non aperte: " + ex.Message);
            }
        }

        // MARK: - Uscita

        private async void Quit()
        {
            // Se una registrazione sta partendo, aspetta che sia partita: poi la chiude bene.
            while (busy) await Task.Delay(100);
            if (recorder != null)
            {
                var current = recorder;
                var stats = await Task.Run(() => current.Stop());
                Diagnostics.Log("Stop all'uscita: " + Diagnostics.F(stats.Seconds, 2) + " s scritti");
                recorder = null;
            }
            // Una conversione partita da Stop: qualche secondo per finirla, poi il WAV lo salva il recupero al prossimo avvio.
            if (saving != null) await Task.WhenAny(saving, Task.Delay(TimeSpan.FromSeconds(10)));
            ExitThread();
        }

        private void OnSessionEnding(object sender, SessionEndingEventArgs e) =>
            StopForSystem("Registrazione fermata: Windows si sta spegnendo.");

        private void OnPowerModeChanged(object sender, PowerModeChangedEventArgs e)
        {
            if (e.Mode == PowerModes.Suspend) StopForSystem("Registrazione fermata: il PC è andato in sospensione.");
        }

        /// <summary>
        /// Chiude subito il WAV di lavoro, da qualunque thread arrivi l'evento di sistema: qui la conversione non fa in tempo.
        /// Parte subito dopo in background; se Windows chiude l'app prima, la finisce il recupero al prossimo avvio.
        /// </summary>
        private void StopForSystem(string reason)
        {
            var current = recorder;
            if (current == null) return;
            try
            {
                var stats = Task.Run(() => current.StopWithoutSaving()).Result;
                Diagnostics.Log(reason + " " + Diagnostics.F(stats.Seconds, 2) + " s scritti");
            }
            catch (Exception ex)
            {
                Diagnostics.Log("Stop di sistema non riuscito: " + ex.GetBaseException().Message);
            }
            string pending = current.OutputPath;
            OnUi(() =>
            {
                if (recorder != current) return;
                lastFile = pending;
                Finish();
                message = reason;
            });
            Task.Run(() => current.SaveRecording()).ContinueWith(t => OnUi(() =>
            {
                if (lastFile != pending) return;
                if (t.Status == TaskStatus.RanToCompletion && t.Result) { lastFile = current.OutputPath; return; }
                lastFile = null;
                if (message == reason) message = NotSavedMessage;
            }));
        }

        private const string NotSavedMessage = "Registrazione non salvata: la recupero al prossimo avvio.";

        private void OnUi(Action action)
        {
            try { invoker.BeginInvoke(action); }
            catch (InvalidOperationException) { }
        }

        protected override void ExitThreadCore()
        {
            SystemEvents.SessionEnding -= OnSessionEnding;
            SystemEvents.PowerModeChanged -= OnPowerModeChanged;
            // Chiude il WAV anche se l'app esce durante una registrazione: lo salva il recupero al prossimo avvio.
            if (recorder != null)
            {
                var current = recorder;
                recorder = null;
                Task.Run(() => current.StopWithoutSaving()).Wait(TimeSpan.FromSeconds(30));
            }
            try { saving?.Wait(TimeSpan.FromSeconds(5)); }
            catch (AggregateException) { }
            meterTimer.Stop();
            callTimer.Stop();
            updateTimer.Stop();
            CloseNotice();
            overlay?.Close();
            feedback?.Close();
            hotkey.Dispose();
            tray.Visible = false;
            tray.Dispose();
            base.ExitThreadCore();
        }
    }
}
