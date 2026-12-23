# Test archives

- `Rar*.rar`, `Rar2.multi.r0*`: test archives of SharpCompress (https://github.com/adamhathcock/sharpcompress,
  tests/TestArchives/Archives), MIT licence.
- `Test.*.7z*`: made by 7-Zip from three small files (an .organ and two pseudo-random "samples"), solid, not solid and
  split in 100 KB parts (.7z.001, .002…).

Used by ManagedArchiveTests: SharpCompress (Linux/macOS) must read every file exactly as 7z.dll does.
