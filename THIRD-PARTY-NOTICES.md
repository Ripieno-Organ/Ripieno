# Ripieno: licenza e componenti di terzi

Ripieno è software libero: si distribuisce secondo la **GNU General Public License versione 3 o successiva**
(testo completo nel file `LICENSE`). Chi riceve il programma riceve anche i sorgenti.

Questo file elenca quello che Ripieno contiene o porta da altri progetti. Non è un parere legale.

## Codice portato da progetti GPL

| Progetto | Licenza | Cosa è stato portato in C# |
| --- | --- | --- |
| GrandOrgue (<https://github.com/GrandOrgue/grandorgue>) | GPL-2.0-or-later | lettura/scrittura dei file ODF e delle combinazioni, temperamenti, disposizione dei pannelli e dei bottoni, allineamento dei rilasci e staccato nel motore audio, riverbero e logica del setter |
| OdfEdit © Eric Turpault (<https://github.com/GrandOrgue/OdfEdit>) | GPL-3.0 | passi di conversione dei set campionati e tabella degli attributi (`HwObjectsAttributesDict.txt`) |

I file derivati citano la loro origine nei commenti. Le immagini della console di GrandOrgue in
`src/Ripieno.Avalonia/GoImages` vengono dal progetto GrandOrgue (GPL-2.0-or-later).

## Librerie

| Componente | Licenza | Dove |
| --- | --- | --- |
| NAudio 2.2.1, © Mark Heath | MIT | `licenses/NAudio-license.txt` |
| Concentus 2.2.2 (porting C# di Opus) © Xiph.Org Foundation, Skype Limited, CSIRO, Microsoft Corp., Logan Stromberg e altri | BSD a 3 clausole | `licenses/Concentus-LICENSE.txt` |
| PortAudio © Ross Bencina e Phil Burk (`portaudio.dll`) | MIT | `src/Ripieno.Avalonia/Native/LICENSE-PortAudio.txt` |
| 7-Zip 24.08 (`7z.dll`, x64) © Igor Pavlov: legge RAR, 7z e zip per «Importa organo» | GNU LGPL 2.1 o successiva, più la restrizione unRAR (il codice RAR serve solo a decomprimere, non a ricreare il formato RAR) | `src/Ripieno.Avalonia/Native/7-Zip License.txt` |
| SharpCompress 0.50.8 © Adam Hathcock e altri: legge RAR e 7z per «Carica nuovo organo» su Linux e macOS (e su Windows quando manca `7z.dll`) | MIT; il decodificatore RAR deriva da unRAR ed è usato solo per decomprimere | <https://github.com/adamhathcock/sharpcompress> |
| ASIO SDK © Steinberg Media Technologies GmbH, dentro PortAudio | GPL-3.0 (una delle due licenze offerte da Steinberg) | <https://www.steinberg.net/developers/> |
| WavPack 5.7.0 © 1998-2024 David Bryant (decodificatore portato in C#) | BSD a 3 clausole | testo nell'intestazione di `src/Ripieno.Player.Engine/Samples/WavPackDecoder.cs` |
| ONNX Runtime 1.29.0 © Microsoft Corporation | MIT | `licenses/OnnxRuntime-LICENSE.txt` |
| SkiaSharp 3.119.4 © Xamarin Inc., Microsoft Corporation | MIT | `licenses/SkiaSharp-LICENSE.txt` |
| Whisper.net 1.8.1 © Sandro Hanea e altri, con whisper.cpp © Georgi Gerganov (dettatura delle strofe in «Scrivi»); modello Whisper «small» di OpenAI, scaricato al primo uso | MIT (anche i pesi del modello) | <https://github.com/sandrohanea/whisper.net>, <https://github.com/ggerganov/whisper.cpp> |
| Docnet.Core 2.6.0 © Modestas Petravicius, con PDFium © The PDFium Authors (disegna le pagine di un PDF scansionato per sfogliarle e ritagliarle) | MIT (Docnet), BSD a 3 clausole / Apache 2.0 (PDFium) | <https://github.com/GowenGit/docnet> |
| PdfPig 0.1.16 © UglyToad (legge note e parole dai PDF di MuseScore) | Apache 2.0 | <https://github.com/UglyToad/PdfPig> |
| Avalonia 12.1.5 © AvaloniaUI OÜ e altri (finestre e pagine) | MIT | <https://github.com/AvaloniaUI/Avalonia> |
| LibTiff.NET 2.4.660 © Bit Miracle (legge i TIFF) | BSD a 3 clausole | <https://github.com/BitMiracle/libtiff.net> |
| Clipper2 2.0.0 © Angus Johnson (ritaglia i contorni dei tasti in prospettiva) | Boost Software License 1.0 | <https://github.com/AngusJohnson/Clipper2> |

ASIO è un marchio di Steinberg Media Technologies GmbH. `portaudio.dll` si costruisce con
`src/Ripieno.Avalonia/Native/build-portaudio.cmd`, che scarica l'SDK da Steinberg.

## Dati e immagini

- **Risposte all'impulso** in `assets/ImpulseResponses`: OpenAIR (<https://www.openairlib.net>), Audiolab,
  University of York, licenza **CC BY 4.0**. Autori, fonti e modifiche fatte da Ripieno sono in
  `assets/ImpulseResponses/CREDITS.md`, ripresi anche nelle Impostazioni del programma.
- **Foto della schermata di caricamento** in `src/Ripieno.Avalonia/LoadingPhotos`: 21 foto di organi da Wikimedia
  Commons, licenza **CC BY-SA 3.0/4.0**, ridotte e sfocate da Ripieno (le versioni modificate restano CC BY-SA).
  Autori, licenze e link agli originali sono in `src/Ripieno.Avalonia/LoadingPhotos/CREDITS.md`.
- **Carattere Bravura** in `src/Ripieno.Avalonia/Fonts` (note sulle partiture): © Steinberg Media Technologies GmbH,
  licenza **SIL Open Font License 1.1** (`OFL.txt` accanto al file).
- **Brani d'organo** in `Canti` (una sola cartella, il momento è un'etichetta dentro ogni brano): brani di The Mutopia Project (<https://www.mutopiaproject.org>), musica di
  pubblico dominio, file MIDI e PDF in **pubblico dominio** o **CC BY / CC BY-SA**; ogni brano con il suo numero Mutopia e
  la sua licenza è in `Canti/Musica - Mutopia - licenze.txt` (i brani senza momento) e, per quelli di Uscita e Offertorio (Bach e la Marcia nuziale di Mendelssohn, sempre da
  Mutopia), in `Canti/Bach - Mutopia - licenze.txt`. I file MIDI stanno invariati dentro i `.cantoRipieno`.
- **Brani d'organo di J. S. Bach di «Suzuchan's Classic MIDI»** (<https://suzumidi.com>), nel pacchetto scaricabile
  (`Canti`, etichetta Uscita, non nel repository): MIDI by Suzuchan (Kaoru Suzuki), © 1995-2017 Suzuki Software,
  **usati con permesso scritto dell'autore** (19/12/2026: uso libero, anche commerciale). Testo del permesso in
  `licenses/Suzuchan-Classic-MIDI.txt`. I file MIDI stanno invariati dentro i `.cantoRipieno`.
- **Temi della console** del programma (legno, carta, porcellana, tastiere): disegnati dal codice, nessuna
  immagine di terzi. I temi creati dagli utenti nella cartella `Themes` restano di chi li fa.

- **Modelli PaddleOCR** PP-OCRv6 small (riconoscimento e rilevamento del testo, alfabeto latino) in `assets/OCR`,
  pubblicati nella cartella `OCR` accanto a Ripieno.exe: © PaddlePaddle Authors (<https://github.com/PaddlePaddle/PaddleOCR>),
  conversione ONNX di RapidAI (<https://github.com/RapidAI/RapidOCR>), licenza **Apache 2.0** (`assets/OCR/LICENSE-PaddleOCR.txt`).

## Cosa non si distribuisce

- **Campioni e definizioni degli organi** (WAV e file di definizione dei sample set): sono di chi li
  ha prodotti, con licenze proprie. Ripieno non li include e non li carica direttamente; li legge soltanto, se sono
  in chiaro, per convertirli sul PC dell'utente. I set protetti (campioni cifrati) non si convertono.
- **I file `.organ` convertiti**: derivano dal sample set di partenza e ne seguono la licenza.

## Dati di prova

`tests/Ripieno.Player.Tests/Data/wavpack-demo-bourdon-103G.wav` è una canna dell'organo demo di GrandOrgue (GPL).
