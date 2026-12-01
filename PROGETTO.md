# cornetta

Per ora c'è solo la sezione Parti, che serve al Grafo. Le altre sezioni del metodo (Servizio, Persone, Strumenti) arrivano dopo.

## Parti
Sei parti. Le prime tre sono l'app Mac, la quarta è l'app Windows; il sito e il rilascio stanno sotto le due app.

### Registrazione audio Mac
Cosa: il cuore dell'app Mac. Si accorge di una chiamata dal microfono in uso, cattura microfono e audio di sistema, livella le voci, mescola le tracce e scrive il file m4a.
Dove: `Sources/CornettaCore/CallDetector.swift`, `SystemAudioTap.swift`, `AggregateDevice.swift`, `AudioRouting.swift`, `CallRecorder.swift`, `Mixer.swift`, `TrackWriter.swift`, `VoiceLeveler.swift`, `VoiceActivity.swift`, `TapSilenceMonitor.swift`, `RecordingFinalizer.swift`, `FileNaming.swift`.
Porte: avvisa l'app quando parte e finisce una chiamata; consegna il file alla libreria.
Si prova con: `scripts/test.sh` (`Tests/CornettaCoreTests/`).

### Registrazione schermo Mac
Cosa: registra lo schermo insieme all'audio della chiamata, con l'audio mescolato come nella registrazione solo audio.
Dove: `Sources/CornettaCore/ScreenRecorder.swift`, `ScreenFileWriter.swift`, `ScreenAudioMix.swift`, `ScreenEncoding.swift`; `Sources/Cornetta/ScreenRecording.swift`, `HeadlessScreen.swift`.
Porte: riusa il mix della registrazione audio; consegna il video alla libreria.
Si prova con: `scripts/test.sh` (`ScreenRecordingTests.swift`).

### App Mac
Cosa: l'app nella barra dei menu: pannello di registrazione, libreria delle chiamate, benvenuto, trascrizione sul Mac col motore vocale di Apple, aggiornamenti con Sparkle, feedback e telemetria a lista chiusa.
Dove: `Sources/Cornetta/` (`CornettaApp.swift`, `RecorderModel.swift`, `Library.swift`, `LibraryView.swift`, `OverlayViews.swift`, `FloatingPanel.swift`, `Welcome.swift`, `SpeechEngine.swift`, `UpdateManager.swift`, `Telemetry.swift`, `Feedback.swift`); `Sources/CornettaCore/Transcript.swift`, `TelemetryFields.swift`, `Diagnostics.swift`.
Porte: comanda le due registrazioni; manda feedback e telemetria al Worker; legge il feed degli aggiornamenti dal sito.
Si prova con: `scripts/test.sh` (`TranscriptTests.swift`, `TelemetryFieldsTests.swift`).

### App Windows
Cosa: l'app Windows in beta, in .NET Framework 4.8: icona nell'area di notifica, rilevamento della chiamata, cattura dai dispositivi del ruolo Comunicazioni, mix e file. Fa le stesse cose dell'app Mac con il suo codice.
Dove: `windows/src/Cornetta.Core/` (`CallDetector.cs`, `RecordingPipeline.cs`, `Mixer.cs`, `VoiceLeveler.cs`, `SilenceWatch.cs`, `TelemetryPayload.cs`, `FeedSignature.cs`); `windows/src/Cornetta.App/` (`TrayApp.cs`, `Recorder.cs`, `AudioDevices.cs`, `Updates.cs`).
Porte: manda feedback e telemetria al Worker; legge il feed Windows firmato dal sito.
Si prova con: `cd windows && dotnet test Cornetta.Windows.sln`; in CI anche `--smoke-tray`.

### Sito e servizi
Cosa: il Worker Cloudflare di cornetta.stellakamikaze.org. Serve pagine, DMG e feed degli aggiornamenti, conta visite e download, riceve feedback e telemetria e li tiene per un tempo fissato.
Dove: `worker/src/index.js`, `worker/migrations/`, `worker/public/`, `worker/wrangler.toml`; `site-src/`; `scripts/feedback.py`, `scripts/telemetria.py`.
Porte: riceve feedback e telemetria dalle due app; dà a loro i feed degli aggiornamenti; il rilascio vi pubblica i file nuovi.
Si prova con: `cd worker && node --test`.

### Rilascio e aggiornamenti
Cosa: costruisce e firma le versioni nuove: DMG del Mac con la firma di Sparkle, pacchetto Windows con il feed firmato, e pubblica il sito senza perdere i file che non stanno in git.
Dove: `scripts/release.sh`, `scripts/build-dmg.sh`, `scripts/deploy-site.sh`, `scripts/sync-published.py`, `scripts/lib/guardia.sh`; `windows/tools/publish.sh`, `windows/winget/`.
Porte: prende le build delle due app e le mette sul sito; le app installate le trovano al controllo successivo.
Si prova con: `python3 -m unittest discover -s scripts/tests`.
