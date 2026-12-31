# Ripieno

*[Italiano](README.it.md)*

Ripieno is a virtual pipe organ for the computer, made with the liturgy in mind: you play it from MIDI keyboards and a
pedalboard, and it can also accompany the hymns by itself, stanza after stanza, with the words on the score.

- **Organ**: loads sampled organs, draws their console, plays them through WASAPI or ASIO.
- **On demand**: only the start of every pipe is kept in memory, the rest is read while you play, so large organs also
  open on computers with little RAM.
- **Hymns and liturgy**: a library of hymns by moment of the celebration, with refrain, stanzas and words; a page to
  prepare and run a celebration; a page for choir rehearsals.
- **Scores**: a score editor, and a reader that turns scans and PDFs into playable scores.

The program speaks Italian, English, French, German, Hungarian and Spanish. It is still a 0.x version: things change from one release to the next.

## Download

The Windows program (x64) is in [Releases](../../releases). There is nothing to install: unpack the zip into a folder and
start `Ripieno.exe`; to remove it, delete the folder. Settings and working files are kept in `%LocalAppData%\Ripieno`.

When a new version is out Ripieno says so and can update itself: a downloaded copy fetches the new release, checks its
SHA-256 and keeps the previous version; a copy you built yourself is built again from the new sources, on your computer.
You can skip a version, or turn the check off in the settings.

Organ sample sets are not included: free ones are listed at the bottom of the [web site](https://ripieno-organ.github.io/Ripieno/en/#organi).

## Building

You need the .NET 10 SDK and [Rust](https://rustup.rs); on Windows also git and the Visual Studio C++ Build Tools, for PortAudio.

Three commands, in this order, from the folder of the sources. The solution alone (`Ripieno.sln`) does not build the parts in Rust and C++; once the first
two have been run, it can be used as usual.

```
powershell -ExecutionPolicy Bypass -File tools\build-native.ps1   # audio engine and 3D renderer
src\Ripieno.Avalonia\Native\build-portaudio.cmd                   # PortAudio with ASIO and WASAPI
powershell -ExecutionPolicy Bypass -File tools\publish-app.ps1    # the program, in publish\app
```

To build a newer version later, answer «Update now» when Ripieno tells you about it, or run
`tools\aggiorna-da-sorgenti.ps1 -Versione <number>`: it takes the sources of that version into a folder of its own, builds them and
replaces the program in `publish\app`.

If something is missing, each command stops and says what. The program is ready when the last line says "published in".

Linux and macOS: [docs/LINUX-MAC.md](docs/LINUX-MAC.md). Releases are built by
[.github/workflows/release.yml](.github/workflows/release.yml), from the sources of this repository.

## Code signing policy

See [CODE_SIGNING_POLICY.md](CODE_SIGNING_POLICY.md), with the privacy policy.

## Licence

GNU General Public License, version 3 or later: [LICENSE](LICENSE). Parts of Ripieno derive from GrandOrgue and OdfEdit;
these and the other components are listed in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).
