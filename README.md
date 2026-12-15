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
| [Audio Output](https://github.com/mortenbrudvik/ignis-plugin-audiooutput) | 1.0.0 | Morten Brudvik | Switch the sound output device. Type 'audio'. | none |
| [Clipboard History](https://github.com/mortenbrudvik/ignis-plugin-clipboard) | 1.0.1 | Morten Brudvik | Search and paste text you copied. Keeps your last items encrypted on this PC; skips what password managers mark as private. Type 'cb'. | clipboard, paste |
| [Dev Toolbox](https://github.com/mortenbrudvik/ignis-plugin-devtoolbox) | 1.0.1 | Morten Brudvik | Developer helpers: GUIDs, hashes, Base64, URL encoding, JSON, timestamps and colours. Type 'dev'. | clipboard, paste |
| [Emoji](https://github.com/mortenbrudvik/ignis-plugin-emoji) | 1.0.0 | Morten Brudvik | Find an emoji by name or keyword, then copy or paste it. Type 'emoji' and a word, such as 'emoji fire'. | paste |
| [Enify Boards](https://github.com/mortenbrudvik/ignis-plugin-enify) | 2.2.0 | Morten Brudvik | Search and launch Enify boards. Type 'enify &lt;board name&gt;' to search. | launch |
| [Kill Process](https://github.com/mortenbrudvik/ignis-plugin-killprocess) | 1.0.1 | Morten Brudvik | End a running program. Type 'kill' and part of its name. | notifications |
| [Recent Projects](https://github.com/mortenbrudvik/ignis-plugin-recentprojects) | 1.0.1 | Morten Brudvik | Open folders and solutions you used recently in VS Code, Visual Studio and JetBrains IDEs. Type 'proj'. | launch |
| [Snippets](https://github.com/mortenbrudvik/ignis-plugin-snippets) | 1.0.0 | Morten Brudvik | Paste text you use often from a plain text file. Type 'sn'. | clipboard, paste |
| [Timer](https://github.com/mortenbrudvik/ignis-plugin-timer) | 1.0.0 | Morten Brudvik | Start countdown timers and get a notification when they end. Type 'timer 10m tea'. | notifications |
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
  tab (is `publish` enabled, scheduled and green?) or the `expires` of the published index. To keep the repository
  active, merge a commit to `main` well inside the 60 days (a pull request that touches nothing but a note will do):
  a commit is activity, and its publish run signs the index again. **Run workflow** on `publish` signs the index
  again too, but whether GitHub counts it as activity is not documented, so don't rely on it for the 60 days. If
  GitHub has already turned the workflow off, press **Enable workflow** on its page first, then **Run workflow**.
- Never re-run the `deploy` job of a `publish` run on its own (**Re-run failed jobs** after only `deploy` failed, or
  re-running an old run): it deploys that run's index, which can be older than the one already live, and Ignis
  refuses an index whose sequence is lower than one it has seen. Run **Run workflow** on `publish` instead; it builds
  and signs from the newest commit of `main`.
