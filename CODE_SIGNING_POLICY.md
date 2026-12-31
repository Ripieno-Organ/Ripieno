# Code signing policy

Ripieno is applying to the SignPath Foundation programme for open source projects. Once accepted:

> Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by
> [SignPath Foundation](https://signpath.org)

- Only files built by [the release workflow](.github/workflows/release.yml), from the sources of this repository, are
  signed. Libraries of other projects are shipped as their authors made them and are not signed with this certificate.
- Every signing request is approved by hand.

## Roles

- Committers and reviewers: the members of [Ripieno-Organ](https://github.com/Ripieno-Organ)
- Approvers: the owners of [Ripieno-Organ](https://github.com/Ripieno-Organ)

Changes proposed by anyone else are reviewed by a member before they are accepted.

## Privacy policy

This program will not transfer any information to other networked systems unless specifically requested by the user or
the person installing or operating it, with the one exception of the check for a new version:

- When it starts, Ripieno asks GitHub (`api.github.com`) for the number of its latest release. It is an ordinary request that
  carries the name «Ripieno» and nothing about the user, their computer or their version; GitHub sees the address it comes from,
  as with any web page ([GitHub's privacy statement](https://docs.github.com/site-policy/privacy-policies/github-privacy-statement)).
  It can be turned off in Settings › Recording and more: «Tell me when a new version is out».
- A new version is downloaded only when the user says so, and used only if its SHA-256 is the one published by GitHub.

Two optional parts are downloaded when the user asks for the function that needs them: the Whisper speech model from
Hugging Face (dictation of the words, which then runs on the computer itself) and FFmpeg from its build sites. Those sites
see an ordinary download request.
