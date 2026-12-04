# Getting a plugin listed

## What a plugin needs

- Its source is in a public GitHub repository.
- The repository has a license that GitHub recognizes.
- Each release is built by the plugin template's release workflow, or by an equivalent one. The workflow must make a build-provenance attestation for the ZIP, from the release tag.

## How to submit

1. Publish a release of your plugin. Tag it `v<version>`, where the version is the one in `plugin.json`.
2. In a clone of this repository, run:

   ```
   dotnet run --project tools/RegistryTool -- add-version <owner/name> <tag>
   ```

   The tool downloads the ZIP, checks it, verifies its attestation, and writes `plugins/<id>.json`. It also updates the table in `README.md`.
3. Open a pull request. An entry pull request changes only `plugins/<id>.json` and `README.md`.

Any pull request that changes something else (the workflows, the tool, `global.json`, `Directory.*`) is not an entry submission. The owner reviews it as a code change, and a green check does not mean it is accepted.

To list a new version of a plugin that is already listed, run the same command with the new tag.

## What the review looks at

- The source at the attested commit. For an update, the compare link from the previous listed version.
- The permissions the plugin asks for.
- Whether the plugin sees everything the user types.

The owner may decline any plugin or version, without giving a reason.

## What gets a version or a plugin withdrawn

- Malware.
- Collecting data without saying so.
- A broken or harmful release.
- A repository that changes hands to someone who is not trusted.
- A request from the author.

A withdrawn version stays in the index, marked as withdrawn, so that Ignis can warn the people who have it installed.
