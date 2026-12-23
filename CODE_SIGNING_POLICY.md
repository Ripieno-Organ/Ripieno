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
the person installing or operating it.

Two optional parts are downloaded when the user asks for the function that needs them: the Whisper speech model from
Hugging Face (dictation of the words, which then runs on the computer itself) and FFmpeg from its build sites. Those sites
see an ordinary download request.
