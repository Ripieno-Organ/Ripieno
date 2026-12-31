# Ripieno

*[English](README.md)*

Ripieno è un organo a canne virtuale per il computer, pensato per la liturgia: si suona da tastiere MIDI e pedaliera, e
sa anche accompagnare i canti da solo, strofa dopo strofa, con le parole sulla partitura.

- **Organo**: carica organi campionati, ne disegna la console, li suona con WASAPI o ASIO.
- **Su richiesta**: in memoria sta solo l'inizio di ogni canna, il resto si legge mentre si suona; così gli organi grandi
  si aprono anche su computer con poca RAM.
- **Canti e liturgia**: una raccolta di canti per momento della celebrazione, con ritornello, strofe e parole; una pagina
  per preparare e guidare la celebrazione; una pagina per le prove del coro.
- **Partiture**: un editor di partiture e un lettore che trasforma scansioni e PDF in partiture da suonare.

Il programma parla italiano, inglese, francese, spagnolo, tedesco e ungherese. È ancora una versione 0.x: da una versione all'altra le cose cambiano.

## Scaricare

Il programma per Windows (x64) è nelle [Releases](../../releases). Non c'è niente da installare: si estrae lo zip in una
cartella e si avvia `Ripieno.exe`; per toglierlo si cancella la cartella. Impostazioni e file di lavoro stanno in
`%LocalAppData%\Ripieno`.

Quando esce una versione nuova Ripieno lo dice e può aggiornarsi da solo: una copia scaricata prende la versione nuova, ne
controlla l'impronta SHA-256 e conserva quella di prima; una copia compilata da te viene ricompilata dai sorgenti nuovi, sul
tuo computer. Puoi saltare una versione, o spegnere il controllo nelle impostazioni.

I campioni degli organi non sono compresi: quelli gratuiti sono elencati in fondo al [sito](https://ripieno-organ.github.io/Ripieno/it/#organi).

## Compilare

Istruzioni in [README.md](README.md#building). Per Linux e macOS: [docs/LINUX-MAC.md](docs/LINUX-MAC.md).

## Firma del codice

Vedi [CODE_SIGNING_POLICY.md](CODE_SIGNING_POLICY.md) (in inglese), con le regole sulla privacy.

## Licenza

GNU General Public License, versione 3 o successiva: [LICENSE](LICENSE). Alcune parti derivano da GrandOrgue e OdfEdit;
tutti i componenti sono in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
