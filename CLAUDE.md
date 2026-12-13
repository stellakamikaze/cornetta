# Cornetta

Registratore di chiamate gratuito e open source: app Mac (Swift, `Sources/`), app Windows in beta (.NET Framework 4.8, `windows/`), sito e servizi su un Cloudflare Worker (`worker/`). Testi e commenti in italiano. Il taglio di prodotto sta in `PRODUCT.md`, il servizio in `docs/SERVIZIO.md`.

## Comandi

```bash
scripts/test.sh                                  # test Mac (Core e app)
cd windows && dotnet test Cornetta.Windows.sln   # test Windows, girano anche su Mac
python3 -m unittest discover -s scripts/tests   # test degli script (publish, firma, feedback)
cd worker && node --test                         # test del Worker (Node 22, senza dipendenze)
scripts/deploy-site.sh                           # pagine e Worker, da qualunque macchina
scripts/release.sh X.Y.Z "novità" …              # versione Mac: solo da un Mac col certificato
windows/tools/publish.sh X.Y.Z                   # versione Windows, dopo la CI sul tag win-vX.Y.Z
scripts/feedback.py · scripts/telemetria.py      # feedback e dati di funzionamento
```

## Regole

- Il sito e il servizio sono chiusi per sempre (Federico, 13/12/2026; spenti dal 18/11). NON lanciare `scripts/deploy-site.sh`, `scripts/release.sh` né `windows/tools/publish.sh`: rimettono online il dominio. Una versione nuova si allega a mano a una release di GitHub. Senza `CornettaServiceURL` e `SUFeedURL` in Info.plist (Mac) e con `ServiceUrl` vuoto (Windows) l'app non manda telemetria e nasconde feedback e aggiornamenti.
- Un dato nuovo che parte dall'app o dal Worker entra prima in `/privacy/`, `/en/privacy/` e `llms.txt`, poi nel codice.
- La telemetria accetta solo eventi e valori a lista chiusa (`validateTelemetry`): niente testo libero, niente nomi di file o dispositivi.
- Ogni guasto trovato su una macchina vera diventa un controllo in CI o nei test prima del rilascio successivo.

## Errori comuni

- NON pubblicare con `wrangler deploy` a mano: toglie dal sito DMG e feed Windows, che non stanno in git. Usa `scripts/deploy-site.sh`.
- NON rigenerare la chiave EdDSA di Sparkle, la chiave del feed Windows né il certificato «Cornetta Self-Signed»: le app installate rifiutano gli aggiornamenti o perdono i permessi. Si ripristinano dal backup.
- NON attivare il runtime rinforzato col certificato locale: senza Team ID Sparkle non si carica. Serve solo con un Developer ID.
- NON mettere `kAudioAggregateDeviceTapAutoStartKey` a true: su macOS 26 l'aggregate col tap non parte (zero callback).
- NON leggere il JSON delle trascrizioni col decoder di default: le date sono ISO 8601 e tutto risulta «Da trascrivere». Usa `Transcript.decoder`.
- NON aprire una finestra in `applicationDidFinishLaunching` di un'app MenuBarExtra: non arriva sullo schermo. Aprila dopo, con `asyncAfter` di 0,5 s.
- NON premere i pulsanti di Sparkle con `click` di System Events nelle prove: blocca osascript. Usa `perform action "AXPress"`.
- NON usare i predefiniti generali su Windows al posto di quelli del ruolo Comunicazioni: le chiamate passano da lì. Il microfono generale serve solo se manca quello di Comunicazioni; l'uscita generale si ascolta in aggiunta, mai al suo posto.
- NON aprire su Windows un flusso che suona sull'uscita delle chiamate né il microfono nella categoria predefinita: Windows lo prende per una chiamata e abbassa gli altri suoni di circa 18 dB, anche la call nel browser, che Cornetta registra già abbassata. `SetDuckingPreference` non basta. Il microfono va in categoria Media (`AudioDevices.MediaCategory`), il flusso di silenzio solo sull'uscita generale.
- NON fidarti di selftest e `--render-ui` per l'avvio su Windows: non passano dal costruttore di `TrayApp`. La CI prova l'app vera con `--smoke-tray`.
- NON aspettarti che una build di prova Windows (0.0.<run>) scarichi il feed pubblicato: Velopack rifiuta una versione più bassa.
- NON lasciare wrangler o una GitHub Action sulla sola versione principale (4, v7): wrangler ha una versione esatta, uguale in tutti gli script, e le GitHub Actions uno SHA col commento della versione (`scripts/tests/test_pins.py`). Per aggiornarle scegli una versione uscita da almeno due settimane.
- NON pubblicare il Worker prima di applicare una migration nuova di `worker/migrations/`: la telemetria risponde 503 finché la colonna manca (`docs/SERVIZIO.md`).
- NON verificare un deploy al primo colpo: per qualche secondo Cloudflare può servire i file vecchi o un 404. Gli script riprovano sei volte.
- NON compilare l'app con l'SDK 27 dei Command Line Tools: manca il plugin delle macro di SwiftUI («SwiftUIMacros not found»). Compila con `SDKROOT=/Library/Developer/CommandLineTools/SDKs/MacOSX26.5.sdk swift build` (Mac mini, 3/11/2026). Con lo stesso `SDKROOT` girano `scripts/test.sh` e `scripts/release.sh`: `test.sh` aggiunge da solo il percorso del plugin di Testing.
