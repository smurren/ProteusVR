# ProteusVR — Coding Agent Instructions

## Game Files and Workspace

- Treat the original Steam game installation as read-only.
- Build and test using isolated game copies under the ignored `local/` directory.
- Keep proprietary game files, decompiled source, research output, generated binaries, and private diagnostics out of version control.
- Do not modify system settings or SteamVR configuration without explicit approval.

## Dependencies and Security

- Obtain approval before downloading or installing dependencies.
- Use official sources and verify pinned versions, signatures, and hashes where applicable.
- Review dependency licenses, transitive inputs, and build scripts.
- Build ProteusVR locally and avoid unofficial precompiled mod binaries.

## Testing and Validation

- Run automated game launches and renderer fixtures silently. Pass `--mute` to ProteusVR where applicable.
- Use `SDL_AUDIODRIVER=dummy` for fixtures that start stock audio directly or use an older bootstrap. Audio fixtures may use SDL's silent disk driver.
- Leave manually operated gameplay and headset benchmarks unmuted by default.
- Preserve established behavior, visual quality, and capability-based fallbacks.
- Run relevant regression checks and distinguish automated test results from live headset observations.
- Refer to the [architecture overview](docs/architecture.md) and [release verification guide](docs/release.md) for development and testing procedures.

## Git and Releases

- Read-only Git inspection is permitted.
- Coding agents must not stage, commit, push, create tags, publish releases, modify remotes, or rewrite Git history.
- These operations are managed by the repository maintainer.
- Report recommended staging lists and commit messages at development checkpoints.