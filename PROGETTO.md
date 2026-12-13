# cornetta

In pensione dal 13/12/2026 (decisione di Federico): niente sviluppo, sito chiuso, repo archiviato.

Le sezioni Parti, Servizio, Persone e Strumenti servono al Grafo (1/12/2026).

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
Chiuso per sempre dal 18/11/2026 (decisione di Federico, 13/12/2026). Cosa: il Worker Cloudflare di cornetta.stellakamikaze.org. Serve pagine, DMG e feed degli aggiornamenti, conta visite e download, riceve feedback e telemetria e li tiene per un tempo fissato.
Dove: `worker/src/index.js`, `worker/migrations/`, `worker/public/`, `worker/wrangler.toml`; `site-src/`; `scripts/feedback.py`, `scripts/telemetria.py`.
Porte: riceve feedback e telemetria dalle due app; dà a loro i feed degli aggiornamenti; il rilascio vi pubblica i file nuovi.
Si prova con: `cd worker && node --test`.

### Rilascio e aggiornamenti
Cosa: costruisce e firma le versioni nuove: DMG del Mac con la firma di Sparkle, pacchetto Windows con il feed firmato, e pubblica il sito senza perdere i file che non stanno in git.
Dove: `scripts/release.sh`, `scripts/build-dmg.sh`, `scripts/deploy-site.sh`, `scripts/sync-published.py`, `scripts/lib/guardia.sh`; `windows/tools/publish.sh`, `windows/winget/`.
Porte: prende le build delle due app e le mette sul sito; le app installate le trovano al controllo successivo.
Si prova con: `python3 -m unittest discover -s scripts/tests`.

## Servizio
I momenti di Cornetta per chi la usa e per chi la mantiene, nell'ordine in cui arrivano.

### Installazione
Cosa: la persona apre il sito, scarica il DMG o l'installer Windows e supera il blocco di macOS o di SmartScreen. Ogni download manda un avviso a Federico.
Con: Chi registra, Sito e servizi, Cloudflare, Homebrew e winget, Plausible, Telegram
Fonte: `PRODUCT.md` (Capabilities and Constraints), `README.md` (Installazione), `worker/src/index.js`

### Avvio della registrazione
Cosa: quando un'app usa il microfono, Cornetta propone di registrare; un clic o la scorciatoia avvia la cattura. Dal menu del Mac parte anche il video dello schermo.
Con: Chi registra, App Mac, App Windows, Registrazione audio Mac, Registrazione schermo Mac
Fonte: `Sources/CornettaCore/CallDetector.swift`, `windows/src/Cornetta.Core/CallDetector.cs`, `README.md` (Uso)

### Salvataggio e trascrizione
Cosa: allo stop i file di lavoro diventano il `.m4a` in `~/Music/Cornetta/`. Da macOS 26 la trascrizione parte da sola e finisce nella finestra Registrazioni.
Con: Chi registra, Registrazione audio Mac, App Mac, App Windows
Fonte: `Sources/CornettaCore/RecordingFinalizer.swift`, `Sources/Cornetta/SpeechEngine.swift`, `README.md` (Trascrizione)

### Feedback e dati di funzionamento
Cosa: dall'app partono il feedback, su richiesta, e gli eventi a lista chiusa. Federico riceve l'avviso del feedback e li legge con gli script del repo.
Con: Chi registra, Federico, Sito e servizi, Telegram, GitHub
Fonte: `scripts/feedback.py`, `scripts/telemetria.py`, `docs/SERVIZIO.md` (Dati)

### Versione nuova
Cosa: lo script di rilascio costruisce e firma la versione e la pubblica sul sito; la release GitHub tiene una copia dei file.
Con: Arturo, Rilascio e aggiornamenti, Sito e servizi, GitHub, Homebrew e winget
Fonte: `scripts/release.sh`, `windows/tools/publish.sh`, `docs/SERVIZIO.md` (Worker e dominio)

### Aggiornamento sulle app
Cosa: all'avvio e ogni 4 ore le app leggono il feed del sito. Sparkle sul Mac e Velopack su Windows installano la versione nuova dopo l'avviso in primo piano.
Con: Chi registra, App Mac, App Windows, Sito e servizi
Fonte: `Sources/Cornetta/UpdateManager.swift`, `windows/src/Cornetta.App/Updates.cs`

## Persone

### Chi registra
Cosa: chiunque registri una chiamata dal computer, su Mac o su Windows. Molti non sono tecnici e arrivano dal link di un amico o da una ricerca.
Con: App Mac, App Windows, Sito e servizi
Fonte: `PRODUCT.md` (Users)

### Federico
Cosa: decide il taglio del prodotto, riceve su Telegram un avviso per ogni download e ogni feedback e tiene i segreti nel gestore password.
Con: Telegram, Feedback e dati di funzionamento
Fonte: `PRODUCT.md` (Positioning), `docs/SERVIZIO.md` (Segreti del Worker)

### Arturo
Cosa: scrive codice e test, prepara le versioni e pubblica il sito con gli script del repo, secondo le regole di `CLAUDE.md`.
Con: Rilascio e aggiornamenti, Sito e servizi, GitHub
Fonte: `CLAUDE.md` (Comandi, Regole, Errori comuni)

## Strumenti

### Cloudflare
Cosa: il Worker `cornetta` sul dominio cornetta.stellakamikaze.org, con il database D1 della telemetria, il KV dei feedback e i limiti di frequenza.
Con: Sito e servizi, Rilascio e aggiornamenti
Fonte: `worker/wrangler.toml`, `docs/SERVIZIO.md` (Mappa, Dati)

### GitHub
Cosa: il repo `stellakamikaze/cornetta`, la CI di Windows e le release con DMG e installer, che fanno da backup dei file pubblicati. I feedback scelti diventano issue pubbliche.
Con: Rilascio e aggiornamenti, App Windows, Feedback e dati di funzionamento
Fonte: `docs/SERVIZIO.md` (File pubblicati persi), `scripts/feedback.py`

### Telegram
Cosa: il bot @autoarturobot manda a Federico un avviso per ogni download di una persona e per ogni feedback, con un tetto di due al minuto per tipo.
Con: Sito e servizi, Federico
Fonte: `worker/src/index.js` (Avvisi su Telegram), `docs/SERVIZIO.md` (Segreti del Worker)

### Plausible
Cosa: conta le visite al sito senza cookie e i download dal server. Gira sul server di Federico, e il Worker lo serve dal dominio di Cornetta.
Con: Sito e servizi, Installazione
Fonte: `docs/SERVIZIO.md` (Statistiche delle visite), `worker/src/index.js`

### Homebrew e winget
Cosa: il tap personale `stellakamikaze/homebrew-tap`, che `release.sh` aggiorna a ogni versione. Per winget il manifest sta in `windows/winget/` e l'inserimento passa da una PR a `microsoft/winget-pkgs`.
Con: Rilascio e aggiornamenti, Installazione
Fonte: `docs/SERVIZIO.md` (Distribuzione), `windows/winget/`
