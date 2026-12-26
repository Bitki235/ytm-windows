# Code signing policy

**Status: the releases are not signed yet.** Windows therefore warns before the installer runs; the
[README](../README.md#windows-smartscreen-warning) explains what that means and how to check a download. This page says how signing
will work if the [SignPath Foundation](https://signpath.org) accepts the project. No application has been approved so far.

As soon as releases are signed, this sentence applies, and it will be here and on the release pages:

> Free code signing provided by [SignPath.io](https://about.signpath.io), certificate by [SignPath Foundation](https://signpath.org)

Windows will then show *SignPath Foundation* as the publisher, not the name of the developer.

## What gets signed

- Only programs built from the source code in [this repository](https://github.com/thiomains/ytm-windows), by its
  [release workflow](../.github/workflows/release.yml) on runners of GitHub, for a version tag.
- Components of others are never signed in the name of this project. They keep the signature of their makers or stay unsigned; see
  [THIRD-PARTY-NOTICES.md](../THIRD-PARTY-NOTICES.md). yt-dlp and Deno are not part of the releases: the app downloads them from
  their official releases and checks the SHA-256 checksum.

## Roles

| Role | Who | Task |
|---|---|---|
| Committers and reviewers | [thiomains](https://github.com/thiomains) | Review every pull request before it is merged, including changes to the workflows and build scripts |
| Approvers | [thiomains](https://github.com/thiomains) | Approve every signing request by hand, after checking the tag, the commit and the workflow run it comes from |

Everybody with one of these roles has to use two-factor authentication on GitHub and SignPath. Nobody in the project has access to
the private key of the certificate; it stays with SignPath.

## Privacy

What the app sends, where, and how to turn it off is in [PRIVACY.md](../PRIVACY.md). The installer links to that page before
anything is installed, and it connects to nothing itself.

## If something goes wrong

Report a signed file that does not come from this project, or that does something it should not, as described in
[SECURITY.md](../SECURITY.md). If a signed release, an account or the workflow may be compromised, we stop publishing, look into it
and tell SignPath so that they can revoke the certificate. You can also write to SignPath directly: support@signpath.io.
