# Ignis plugin registry

This is a reviewed list of plugins for [Ignis](https://brudvik.com/ignis), the Windows launcher.

Each listed version is pinned to a release, a commit and the SHA-256 of its ZIP. A person reviewed it before it was added.

## How Ignis will use the list

Ignis does not read the list yet. When it does (as **Browse** and **Updates** in its settings):

- Ignis will fetch the list only when the user turns the plugin list on.
- Ignis will check the list's signature against public keys built into it. `keys/` holds the same public keys, so
  the publishing workflow can check each signature before it publishes.
- Ignis will install only the pinned ZIP, and only if its SHA-256 matches.

The signed index is at:

https://mortenbrudvik.github.io/ignis-plugin-registry/v1/index.json

## Listed plugins

This table is generated from `plugins/`. Do not edit it by hand.

<!-- plugins:start -->
| Plugin | Version | Author | What it does | Permissions |
| --- | --- | --- | --- | --- |
| [Example](https://github.com/mortenbrudvik/ignis-plugin-example) | 1.0.0 | Morten Brudvik | Answers searches that start with 'example'. | none |
<!-- plugins:end -->

## Get your plugin listed

See [CONTRIBUTING.md](CONTRIBUTING.md).

## Maintainer notes

- Protect `main`: require the `test` and `check` jobs of `check.yml`, and require branches to be up to date before
  merging.
- Settings > Actions > General: require approval for all external contributors.
- A pull request runs its own copy of `check.yml`, so a green check proves nothing for a pull request that changes
  `.github/`. Review every pull request that is not a plain entry as a code change.
- The index expires 30 days after it is signed, and `publish.yml` signs it again every Monday. GitHub turns off
  scheduled workflows in a public repository after 60 days without activity (the whole workflow is then disabled);
  the index runs out 30 days after its last signing, and Ignis stops using it. Once a month, check the Actions
  tab (is `publish` enabled, scheduled and green?) or the `expires` of the published index. Before the 60 days are
  up, a commit to `main` or **Run workflow** on `publish` counts as activity and signs the index again. If GitHub has
  already turned the workflow off, press **Enable workflow** on its page first, then **Run workflow**.
