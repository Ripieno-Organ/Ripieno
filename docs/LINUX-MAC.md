# Ripieno su Linux e macOS

Dal 20 novembre 2026 Ripieno (`src/Ripieno.Avalonia`) si compila anche per Linux e macOS. Dal 1 dicembre 2026 nella
soluzione non resta niente di WPF né di Windows Forms, e l'organo 3D non usa più HelixToolkit (DirectX 11, solo Windows):
lo disegna `native/ripieno-3d` (Rust, wgpu: DirectX 12, Vulkan, Metal) su tutti e tre i sistemi, anteprime comprese.
Solo `tools/AsioTest` resta per Windows, perché ASIO esiste solo lì. Nessuno l'ha ancora provato su un Linux o un Mac
veri: il banco di prova è la build di GitHub (`.github/workflows/build.yml`), che compila e lancia i test su Windows,
Ubuntu e macOS (si avvia a mano, Actions › build › Run workflow).

## Cosa serve

| | Linux (Debian/Ubuntu) | macOS |
|---|---|---|
| .NET | SDK 10 | SDK 10 |
| Rust (motore audio e organo 3D nativi) | rustup | rustup |
| Audio | `sudo apt install libportaudio2` | `brew install portaudio` |
| MIDI | `sudo apt install librtmidi6` (o librtmidi7) | `brew install rtmidi` |

Senza PortAudio non c'è suono; senza RtMidi non ci sono tastiere MIDI (il programma parte lo stesso e lo scrive
nell'audio-log).

## Chi usa l'AppImage (da scrivere nella pagina di download)

- **Ubuntu 22.04 o successivo** (o un'altra distribuzione con glibc 2.34 o più nuova). Su Ubuntu 20.04 il motore del suono
  e il 3D non si caricano: `Ripieno --prova-avvio` lo dice (codice 4 e i nomi delle librerie).
- Il sistema deve avere `libasound.so.2` e `libfontconfig.so.1` (ci sono in ogni Ubuntu con la scrivania).
- Il file scaricato va reso eseguibile una volta (Proprietà › «Eseguibile come programma», oppure `chmod +x`), poi doppio
  clic: al primo avvio Ripieno si mette da solo nel menu delle applicazioni e sulla Scrivania (`LinuxLauncher`).
  Vale per ogni ambiente: GNOME di Ubuntu, Cinnamon, MATE, Xfce (Mint, Xubuntu), KDE, LXQt. Dove la Scrivania non mostra icone
  (GNOME di Fedora e Debian) resta la voce nel menu.
- 3D: Vulkan, oppure OpenGL dove Vulkan manca; se la scheda non basta, Ripieno lo dice e il resto funziona.

## Compilare

```sh
sh tools/build-native.sh                       # motore audio -> src/Ripieno.Player.Engine/Native, organo 3D -> src/Ripieno.Avalonia/Native
dotnet build Ripieno.CrossPlatform.slnf         # tutto tranne tools/AsioTest (ASIO = solo Windows)
dotnet test tests/Ripieno.Player.Tests
dotnet publish src/Ripieno.Avalonia -c Release -r linux-x64 --self-contained true -o publish/linux
#                                              (macOS: -r osx-arm64 oppure osx-x64)
```

Da Windows si può controllare che compili per gli altri sistemi (non che funzioni):
`dotnet build src/Ripieno.Avalonia -r linux-x64 --self-contained false -p:BaseIntermediateOutputPath=objx/ -p:BaseOutputPath=binx/`
(cartelle `objx`/`binx` a parte, così la build di tutti i giorni non viene toccata; poi si cancellano).

## Cosa cambia rispetto a Windows

- **Scheda audio**: PortAudio con il suo lato predefinito (ALSA/JACK/PulseAudio su Linux, Core Audio su macOS), al
  posto di WASAPI/ASIO. La scheda chiama il motore nativo senza passare da .NET, come su Windows.
- **Motore nativo**: la stessa crate Rust (`native/ripieno-audio`) come `libripieno_audio.so` / `.dylib`. Il segnale di
  fine blocco è un evento del motore (`signal.rs`, `WakeSignal.cs`) invece di un evento di Windows; il thread di
  missaggio chiede SCHED_FIFO su Linux (se l'utente ha rtprio, come nel gruppo audio) e QoS interattiva su macOS.
- **Organo 3D**: `libripieno_3d.so` / `.dylib` (Vulkan su Linux, Metal su macOS). Senza la libreria il programma
  parte lo stesso e non offre l'organo 3D (`Console3DBuild.Included`); le tastiere «in prospettiva» mostrano le loro
  piccole immagini.
- **MIDI**: RtMidi (`RtMidiIn.cs`) invece di WinMM.
- **RAM**: `/proc/meminfo` su Linux, `sysctl` + statistiche della memoria virtuale su macOS.
- **Campioni**: i nomi scritti in un .organ fatto su Windows vengono trovati anche se le maiuscole non coincidono
  (`RealPathResolver.FindIgnoringCase`).
- **Archivi RAR/7z** di «Carica nuovo organo»: SharpCompress (`ManagedArchive.cs`, tutto .NET) al posto di `7z.dll`,
  sempre in memoria file per file, volumi compresi (.part2.rar, .r00, .7z.001). Su Windows resta `7z.dll` (provata sugli
  archivi veri); SharpCompress anche lì se manca. I test confrontano i due byte per byte (`ManagedArchiveTests`).
- **Registrazione** (video MP4 con suono ALAC 24 bit, FLAC, MP3): FFmpeg come programma a parte, uguale su tutti e tre
  i sistemi (`Ffmpeg.cs`). Lo cerca accanto a Ripieno, in `~/.local/share/Ripieno/ffmpeg` (Windows
  `%LocalAppData%\Ripieno\ffmpeg`) e tra i programmi del sistema (`apt install ffmpeg`, `brew install ffmpeg`); se non
  c'è lo scarica da solo al primo «Registra» che ne ha bisogno, controllando l'impronta SHA-256 (Windows e Linux:
  FFmpeg-Builds, ramo 8.1; macOS: build di Martin Riedl). Il WAV non ha bisogno di niente.
- **Non disponibile fuori da Windows**: il controllo del volume/muto di sistema e del cambio di dispositivo predefinito.
