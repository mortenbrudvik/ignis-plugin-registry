The contract fixture: an index, its signature and the public key that verifies it, made by this repository's own
code. Ignis copies these files unchanged into its tests, so the two repositories agree on the format.
Regenerate it only together with Ignis's copy. The key id is `test-2026-12`; the secret half of the key was discarded.
To regenerate: `IGNIS_REGISTRY_REGENERATE_CONTRACT=1 dotnet test --filter Regenerate_contract_fixture`, and replace Ignis's copy of all three files at the same time.
