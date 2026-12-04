# Getting a plugin listed

## What a plugin needs

- Its source is in a public GitHub repository.
- The repository has a license that GitHub recognizes.
- Each release is built by the plugin template's release workflow, or by an equivalent one. The workflow must make a
  build-provenance attestation for the ZIP, from the release tag.
- The release is built on a GitHub-hosted runner. An attestation made on a self-hosted runner (your own machine) is
  refused: it would only say that your machine built the ZIP.
- Each release has exactly one `.zip` asset: the plugin.
- The version is three numbers without leading zeros, such as `1.2.3` (not `01.2.3`, and no `-beta`), the same in
  `plugin.json` and in the tag `v1.2.3`.

## What you need on your machine

- The .NET SDK 10 (`global.json` asks for 10.0.100 or any later .NET 10 SDK).
- The GitHub CLI, `gh`, installed and signed in (`gh auth login`). `add-version` uses it to read the release,
  verify the attestation and ask GitHub for the repository's name and license.

## How to submit

1. Publish a release of your plugin. Tag it `v<version>`, where the version is the one in `plugin.json`.
2. In a clone of this repository, from its root folder, run:

   ```
   dotnet run --project tools/RegistryTool -- add-version <owner/name> <tag>
   ```

   The tool downloads the ZIP, checks it, verifies its attestation, and writes `plugins/<id>.json`. It also updates
   the table in `README.md`. It takes the repository's name as GitHub spells it.
3. Open a pull request. An entry pull request changes only `plugins/<id>.json` and `README.md`.

Any pull request that changes something else (the workflows, the tool, `global.json`, `Directory.*`) is not an entry
submission. The owner reviews it as a code change, and a green check does not mean it is accepted.

To list a new version of a plugin that is already listed, run the same command with the new tag.

An entry file has one form, the one `add-version` writes. If you edit one by hand (to withdraw a version, say), run
`dotnet run --project tools/RegistryTool -- format plugins/<id>.json` before you commit; the check refuses any other
form, and any field the entry doesn't have.

## What the review looks at

- The source at the attested commit. For an update, the compare link from the previous listed version.
- The release workflow at the attested commit. The check's summary names the workflow that signed the attestation.
- The permissions the plugin asks for.
- Whether the plugin sees everything the user types.
- For a new plugin, the license GitHub recognizes, beside the one in the entry.

The owner may decline any plugin or version, without giving a reason.

## What gets a version or a plugin withdrawn

- Malware.
- Collecting data without saying so.
- A broken or harmful release.
- A repository that changes hands to someone who is not trusted.
- A request from the author.

A withdrawn version stays in the index, marked as withdrawn, so that Ignis can warn the people who have it installed.
A withdrawn plugin takes no new versions. The check lists every change to a withdrawal in its summary, and warns the
owner when a pull request clears one.
