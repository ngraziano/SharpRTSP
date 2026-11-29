# Contributing to SharpRTSP

Contributions are welcome!

## Pull Requests

Every Pull Request (PR) is reviewed by a human maintainer. As maintaining this project is not my primary job, please be patient and keep your changes easy to review:

- Target the `dotnetcore` branch.
- Keep PRs small, focused, and scoped to a single fix or feature.
- Clearly explain **what** changed and **why** in the PR description.
- Avoid breaking changes to the public API whenever possible, or clearly highlight them in the PR description.
- Add or update unit tests in `RTSP.Tests` for bug fixes and new features.
- Make sure the solution builds cleanly and tests pass before submitting:
  - `dotnet build RTSP.sln`
  - `dotnet test RTSP.sln`

## AI-Assisted Contributions

AI tools are accepted as an assistant to help write, refactor, or test code, provided that:
- You remain solely responsible for every line of code you submit—its correctness, security, and quality. Do not submit code you have not read, understood, and tested yourself.
- Avoid adding `Co-authored-by` commit trailers for AI assistants; AI is only a tool, not a co-author.

## Code Style, Compatibility & Language

- Use English for all code, comments, documentation, and PR descriptions. (Remaining French comments in the codebase are historical and will be removed over time.)
- Prefer the latest C# syntax supported by the project while preserving `netstandard2.0` compatibility—for example by using `Meziantou.Polyfill` (already referenced in `RTSP/RTSP.csproj`).

## License

All contributions must comply with the project's **MIT License** (see [`LICENSE`](LICENSE)). By submitting a PR, you confirm that you have the right to license your code under these terms.
