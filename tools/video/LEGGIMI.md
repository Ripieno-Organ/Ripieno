# Video dimostrativi di Ripieno (italiano e inglese)

`make_video.py` monta un video dalle pagine disegnate da Ripieno, senza registrare lo schermo: voci neurali Kokoro (sul PC, licenza Apache 2.0),
organo suonato da RipienoCheck, sottotitoli. Il copione è un file `.json` (esempio: `crediti.json`).

Una volta per PC: `tools\video\prepara.ps1` (vuole ffmpeg e Python 3.13; scarica le voci, circa 350 MB, in
`%LocalAppData%\RipienoVideo`). Voci scelte dall'utente: Sara (italiano) e Heart (inglese).

Un video si rifà tutto con `tools\video\video.ps1 crediti` o `video.ps1 importazione` o `video.ps1 caricamento` o `video.ps1 generali` o `video.ps1 organo` o `video.ps1 composizione` o `video.ps1 canti` (`-SoloScatti` si ferma alle pagine):
le pagine da disegnare sono nel copione, in `shots`; con `library` l'organo di quel file è importato davvero e le pagine
(`Shots.Video.cs`) mostrano una libreria a parte sotto la lettera O:, mai gli organi o le cartelle dell'utente; `library.pages` dice per quale video (`importa`, `carica`, `generali`, `organo`, `composizione` o `canti`). Con `library.composition` (video 06) RipienoCheck fa una composizione dal piano indicato, con i set già in `importato`, e la musica la suona lei. Le voci già
dette e le scene già montate restano in `%LocalAppData%\RipienoVideo` (`voci`, `scene`: si possono cancellare), così un ritocco
rifà solo ciò che cambia. Un video nuovo segue gli stessi passi (con
`RIPIENO_SCATTI_LINGUA` le pagine non mostrano la versione, così il video non invecchia):

1. Pagine, una volta per `it` e una per `en` (PowerShell; le impostazioni dell'utente non vengono toccate):

```
$env:RIPIENO_SCATTI_LINGUA='it'; $env:RIPIENO_SCATTI_SCALA='2'
$env:RIPIENO_SCATTI_MISURA='1920x1080'; $env:RIPIENO_SCATTI_SOLO='primo avvio'; Ripieno.exe --scatti <scatti>\it
$env:RIPIENO_SCATTI_MISURA='1920x2600'; $env:RIPIENO_SCATTI_SOLO='crediti';     Ripieno.exe --scatti <scatti>\it
```

2. Musica: `RipienoCheck play <organo> --midi <brano del copione> --mics all --livello --out <musica>`.
   Organo e registri (`--stops`) sono scritti nel copione, in `music`. Per i crediti è Bureå Extended di Lars Palo e Graham
   Goode (CC BY-SA 2.5 Svezia): vanno nominati nel cartello finale e nella descrizione, e il video ha la stessa licenza.
   `video.ps1 … -Organi <cartella>` se i pacchetti non sono in `E:\Organi Ripieno`; la musica già fatta resta in `lavoro\musica\<brano>`.
3. Montaggio: `%LocalAppData%\RipienoVideo\env\Scripts\python make_video.py crediti.json --shots <scatti> --music <musica>\brano.wav --out <video>`.

Escono un MP4 + SRT per lingua, da pubblicare; l'M4A è il solo audio.

Con `--sound-only` si rifà solo l'audio (musica, livelli), tenendo le immagini dei video già in `--out`. L'organo è portato
sempre alla stessa forza (`ORGAN_LUFS`), qualunque organo suoni.

Nel copione `from` e `to` sono l'inquadratura [x, y, larghezza] all'inizio e alla fine, `focus` la colonna [da x, a x]
che resta accesa, in punti della pagina. Le scene durano quanto la voce più lunga delle due lingue, o almeno `lasts` secondi. Con `pages` al posto di `page` la scena fa vedere più pagine una dopo l'altra. `library.score` = uno spartito da importare, messo in «Scaricati» (video 08). Una scena `clip` è un film
della finestra vera, con il suo suono: i passi sono in `clip` del copione, `from` e `to` i passi fra cui è tagliato (vuole gli organi già preparati per «07 - Suonare»). Le parole che le
voci leggono male si correggono in `SOUNDS`, scritte con i loro suoni.

## Un film al posto delle pagine («07 - Suonare»)

`video.ps1 suonare` non disegna pagine: Ripieno filma la sua finestra vera (`Ripieno.exe --filma`, `MainWindow.Film.Guided.cs`) mentre un mouse
disegnato fa i passi del copione, e si sente l'organo che suona davvero. La finestra sta fuori dallo schermo, il mouse del PC non è toccato e
non si sente niente dalle casse (l'audio va solo nel film, senza scheda). Ogni lingua dura quanto il film. Montaggio di `make_film.py`: con `--montage-only` tiene i film già fatti.

Nel copione, `steps`: `click` (le parole di un tasto, di una card o di un brano, in italiano: le traduce Ripieno), `stop` (`tastiera:registro`, 0 = pedale),
`keys` (`tastiera:note MIDI`), `go` (`x y`, il mouse si sposta e basta), `rest` (niente; con delle parole le aspetta), `end` (aspetta la fine del brano).
Parole che sono solo una parte di un testo, o il nome di un brano, si danno per ogni lingua: `"what": {"it": "Foglio:", "en": "Sheet:"}`.
`at` = non prima di quel secondo del brano; `after` = quanto aspetta il mouse; `lasts` = durata minima. Un passo dura almeno quanto la sua voce.
Passi per scrivere e suonare (video 09-12): «tap» (un clic nel punto «x y»), «field» (la casella accanto a un'etichetta), «type» (testo, lettera per lettera),
«press» (tasti del computer), «note» («battuta rigo nota» nell'Editor partiture), «perform» («da a» in secondi: il brano suonato sulle tastiere come da un organista).
`film.files` mette altri file del repo nell'archivio visto; `film.archive` ci mette i canti confermati fatti dalle pagine di «08 - Canti». La Liturgia di un film parte
senza repertori (cartella `repertori` accanto al film): quelli dell'utente non si vedono e non si toccano.
Se un passo non trova ciò che cerca, il film si ferma e lascia la pagina in `<lingua>.errore.png`, in `lavoro\film\<copione>`.
