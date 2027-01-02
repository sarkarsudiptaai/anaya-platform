# CI workflow — one manual step for Babi

`ci.yml` here is ready but **not active**: Rio's GitHub App cannot push
files under `.github/workflows/`, so it is staged in this folder instead.

To activate (once, ~1 minute, either route):

1. **GitHub web:** open `sarkarsudiptaai/anaya-platform` → Add file →
   Create new file → name it `.github/workflows/ci.yml` → paste the
   contents of `ci.yml` from this folder → Commit.
2. **Local clone:** copy this folder's `ci.yml` to
   `.github/workflows/ci.yml` in your clone, commit, push (your own git
   credentials can push workflows; Rio's App cannot).

Alternative: grant the GitHub App the **Workflows** permission
(repo Settings → GitHub Apps / installation permissions) and Rio will
push it directly next time.

After activation: every push/PR to `main` restores, builds Release,
runs `dotnet test` (PostgreSQL-backed suites self-skip without a test
DB) and dry-runs the migration manifest. First run may surface
environment-only failures — send Rio the run link and it gets fixed,
not silenced with `continue-on-error`.
