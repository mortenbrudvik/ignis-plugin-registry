# Ignis plugin registry

This is a reviewed list of plugins for [Ignis](https://github.com/mortenbrudvik/ignis), the Windows launcher.

Each listed version is pinned to a release, a commit and the SHA-256 of its ZIP. A person reviewed it before it was added.

## How Ignis uses the list

- Ignis fetches the list only when the user turns the plugin list on.
- Ignis checks the list's signature against the keys in `keys/`.
- Ignis installs only the pinned ZIP, and only if its SHA-256 matches.

The signed index is at:

https://mortenbrudvik.github.io/ignis-plugin-registry/v1/index.json

## Listed plugins

This table is generated from `plugins/`. Do not edit it by hand.

<!-- plugins:start -->
| Plugin | Version | Author | What it does | Permissions |
| --- | --- | --- | --- | --- |
<!-- plugins:end -->

## Get your plugin listed

See [CONTRIBUTING.md](CONTRIBUTING.md).

## Maintainer notes

- Require the `test` and `check` jobs of `check.yml` on `main`.
- Settings > Actions > General: require approval for all external contributors.
- A pull request runs its own copy of `check.yml`, so a green check proves nothing for a pull request that changes `.github/`. Review every pull request that is not a plain entry as a code change.
