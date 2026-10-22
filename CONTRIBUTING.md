# Contributing to Minimal Launcher

Thanks for your interest in helping build Minimal Launcher! This guide will
help you get started.

## Getting Started

### Prerequisites

- [.NET SDK](https://dotnet.microsoft.com/download) 8.0 or later
- The .NET MAUI workload: `dotnet workload install maui`
- [Git](https://git-scm.com/)
- Android SDK/emulator (installed automatically with the MAUI workload) or a
  physical Android device with USB debugging enabled
- A code editor (Visual Studio 2022 17.8+, or VS Code with the C# Dev Kit
  and .NET MAUI extensions)

### Local Development Setup

```bash
# Clone the repository
git clone https://github.com/Zaiyai/minimal-launcher.git
cd minimal-launcher

# Restore dependencies and confirm the MAUI workload is installed
dotnet workload restore
dotnet restore

# Build and run on a connected device or emulator
dotnet build -t:Run -f net8.0-android
```

Alternatively, open the `.sln` file in Visual Studio, select an Android
emulator or connected device as the target, and press Run/Debug.

The SQLite database file is created automatically on first launch inside the
app's local data directory; no external database setup is required.

## Branching Strategy

We use a simple two-tier branch strategy. **Never commit directly to `main`.**

| Tier | Branch | Purpose | Pull Request Target |
| :--- | :----- | :------ | :------------------ |
| 1 | Feature branches (`feat/*`, `design/*`, or `**/**`) | Isolated work for features, fixes, docs, chores, and design | `main` |
| 2 | `main` | Production / release | None |

### Workflow

1.  **Create a branch** from `main`:
    ```bash
    git switch main
    git pull
    git switch -c feat/your-change
    ```

2.  **Make your changes** and commit with a clear message.

3.  **Push** your branch:
    ```bash
    git push -u origin feat/your-change
    ```

4.  **Open a Pull Request** from your feature branch into `main`. Our
    [PR template](.github/PULL_REQUEST_TEMPLATE.md) will guide you through
    the required information.

5.  **Request a review** when possible. On this small team, a maintainer
    review is encouraged but not required to merge — use your judgment on
    when a second pair of eyes would help (larger changes, gesture/input
    logic, database schema changes).

6.  **Address any feedback** by pushing additional commits to your branch.

7.  Once checks pass, merge into `main`.

### Merge Rules

- Contributors without maintainer access should still request a review
  before merging when the change is non-trivial.
- Use a merge commit for every PR. Do not use squash merges.
- Rebase only to update your own feature branch with `main` before merge.
  Do not rebase `main`.
- Do not force-push `main`.

## Commit Message Guidelines

Every commit MUST follow Conventional Commits 1.0.0 so its intent is clear
to people and automation.

### Format

```text
<type>[optional scope][optional !]: <description>

[optional body]

[optional footer(s)]
```

- `type` is required and lowercase. Use `feat` for new functionality and
  `fix` for bug fixes.
- Use a scope when it adds useful context: `feat(gestures): add pinch to
  reorder`.
- Keep the description short and imperative.
- Add a body after one blank line when the change needs context beyond
  the summary.
- Add footers after one blank line, using Git trailer-style tokens such as
  `Refs: #123` or `Reviewed-by: Name`.
- Mark breaking changes with `!` before the colon, a
  `BREAKING CHANGE: <description>` footer, or both. `BREAKING CHANGE` must
  be uppercase.
- Other allowed types include `build`, `chore`, `ci`, `docs`, `style`,
  `refactor`, `perf`, `test`, and `revert`.
- Split unrelated changes into separate commits rather than assigning
  multiple types to one commit.

Examples:
- `feat: add long-press scroll gesture to launcher list`
- `feat(sqlite): persist launch count per app entry`
- `fix: correct icon scaling on high-dpi displays`
- `docs: update MAUI workload setup steps in CONTRIBUTING`
- `chore: bump .NET MAUI to 8.0.10`

```text
feat(db)!: rename AppEntry.Count column to LaunchCount

BREAKING CHANGE: existing local databases must be migrated; the column
`Count` no longer exists on the AppEntry table.
```

## Pull Request Requirements

- Feature branch PRs must target `main` and be up to date with `main`.
- Every PR must include and pass relevant tests where practical (unit
  tests for gesture/ordering logic, UI tests for launcher interactions).
- Bug-fix PRs must include regression coverage for the fixed behavior.
- If your PR changes UI (icon layout, scrolling behavior, settings
  screens), include screenshots or a screen recording.

## Reporting Bugs / Requesting Features

Please use the GitHub Issues tab. Templates are available for
[bug reports](.github/ISSUE_TEMPLATE/BUG_REPORT_ISSUE_TEMPLATE.md) and
[feature requests](.github/ISSUE_TEMPLATE/FEATURE_REQUEST_ISSUE_TEMPLATE.md).

## Questions?

Ask in messenger or open a discussion on GitHub.
