# Development Workflow

GitHub Issues and [Projects](https://github.com/users/Tien-Lam/projects/3) are the source of truth for planning, implementation, review, testing and delivery.

| Product | Responsibility |
| ------- | -------------- |
| [Issues](https://github.com/Tien-Lam/LaunchDeck/issues) | Scope, ownership, decisions, sub-issues, dependencies and acceptance evidence |
| [Projects](https://github.com/users/Tien-Lam/projects/3) | Status, priority and workstream |
| [Milestones](https://github.com/Tien-Lam/LaunchDeck/milestones) | Delivery phases and their exit gates |
| [Pull Requests](https://github.com/Tien-Lam/LaunchDeck/pulls) | Review and merge of code and documentation |
| [Actions](https://github.com/Tien-Lam/LaunchDeck/actions) | Automated checks, builds and authorized publication |
| [Releases](https://github.com/Tien-Lam/LaunchDeck/releases) | Release notes and packages |
| [Wiki](https://github.com/Tien-Lam/LaunchDeck/wiki) | Links to the documents in this repository |

## Documentation

README.md, AGENTS.md and docs/ are canonical. Update the existing document in the same pull request as the change it describes. Do not copy specifications, workflows or task status to the wiki. Operational runbooks belong in Tien-Lam/runbooks. Temporary plans, full captures and full review reports stay in ignored local folders; put short, durable evidence on the issue and pull request.

## GitHub Projects workstream hierarchy

The board's Workstream field has four values:

- **Layout Platform** owns configuration, migration, persistence, shared
  placement, and automated layout confidence.
- **Widget Experience** owns the Game Bar renderer, pages, focus navigation,
  and widget runtime.
- **Live Grid Editor** owns the WPF editing experience, direct manipulation,
  layout controls, and page management.
- **Delivery & Quality** owns workflow, CI/review gates, cross-project release
  readiness, and final release acceptance.

Each workstream is organized as:

1. Ordered milestones describe delivery phases.
2. A parent **Gate:** issue defines each milestone's exit criteria.
3. Independently deliverable work is represented by sub-issues under the gate.
4. `blocked by` relations encode both phase order and cross-project
   prerequisites.
5. The workstream's last milestone contains manual and interactive acceptance
   only.

Do not create an unparented implementation issue when an existing milestone
gate covers the work. Add a sub-issue or reparent the issue to the appropriate
gate.

## Labels

- `Agentic`: can be implemented and verified non-interactively.
- `Manual validation`: requires a person, installed MSIX, Game Bar, physical
  input, platform hardware, or subjective UX acceptance.
- `Architecture`, `Testing`, `Review`, and `Documentation`: identify the
  discipline involved.
- `Feature`, `Improvement`, and `Bug`: retain their normal product meaning.

`Manual validation` and `Agentic` are mutually exclusive. A manual issue must
be in the final milestone of its workstream and must be blocked by that workstream’s
automated hardening gate. Finding a manual requirement during earlier work
does not authorize doing it early; create or update the final-phase issue.

## Status workflow

| Status      | Meaning                                                                                                                                                                        |
| ----------- | ------------------------------------------------------------------------------------------------------------------------------------------------------------------------------ |
| Backlog     | Valid work that is not ready because prioritization or blockers remain.                                                                                                        |
| Todo        | Unblocked, scoped, and ready to start.                                                                                                                                         |
| In Progress | Implementation is active.                                                                                                                                                      |
| In Review   | Implementation and required automated verification are complete; an independent clean-context review is active or awaiting disposition.                                        |
| Done        | Acceptance criteria are met, every blocker is Done, the change is merged where applicable, evidence is recorded, and the latest independent review has no unresolved findings. |
| Canceled    | Work will not be done; the reason and replacement, if any, are recorded.                                                                                                       |
| Duplicate   | Another GitHub issue is the source of truth.                                                                                                                                   |

A blocked dependent issue stays in Backlog. Investigate or fix the dependency
on the blocking issue; do not move or work the dependent issue while any
blocker remains open. Do not start a later milestone merely because an
individual task looks implementable.

## Starting work

Before changing code, tests, workflow files, or living documentation:

1. Find or create the GitHub issue.
2. Confirm its GitHub Projects board, workstream, milestone, parent gate, labels, priority,
   and acceptance criteria.
3. Confirm every `blocked by` issue is Done.
4. Split the issue if it contains independently reviewable outcomes.
5. Assign the issue and move it to In Progress.
6. Use a codex/ branch containing the GitHub issue number when creating a branch.

Small review fixes may remain in the current issue when they are necessary to
meet its existing acceptance criteria. New behavior, broader cleanup, or a
separately reviewable change becomes a sub-issue and may block the current
gate.

## Implementation and commits

- Keep one coherent GitHub issue per branch unless a gate issue explicitly
  coordinates a tightly coupled change.
- Include the issue identifier in branch and pull-request metadata.
- Before review, commit every intended file on the GitHub issue branch
  and confirm `git status --short` is empty. Untracked or modified files are not
  a reviewable delivery state.
- Preserve the repository's existing build, runtime, and non-interactive shell
  rules from `AGENTS.md`.
- Update the issue when scope, risk, or a discovered dependency changes.
- Add a blocker relation instead of writing "blocked" only in prose.
- Do not close a gate until every required sub-issue is Done.

## Automated testing evidence

Every implementation issue must state the regression its tests prevent and the
verification appropriate to its layer. Before moving to In Review, add a
GitHub issue comment containing:

```text
Commit: <immutable commit SHA>
Tree: <git rev-parse <commit>^{tree}>
Automated verification:
- <exact command or CI check>: pass/fail
- <exact command or CI check>: pass/fail
Not run:
- <command or environment>: <reason and tracking issue>
Risks / follow-ups:
- <issue links or none>
```

The pull-request `build-and-test` check writes a readable job summary naming
each exact command and outcome, plus xUnit totals when a TRX result exists. It
always uploads `launchdeck-ci-evidence-<run-attempt>`, including when setup or a
command fails. A PowerShell fallback produces the same outcome table and
placeholder logs if Bun is unavailable. The artifact contains `ci-summary.md`,
one log per named build/test command, and the TRX result when tests ran; GitHub
retains it for 14 days.

Link CI evidence on the GitHub issue with the pull request and workflow-run URL, the
`build-and-test` conclusion, the summary's build/xUnit outcomes, and the exact
artifact name. When a command fails, cite its named log rather than rerunning
solely to discover which project failed. A missing TRX after a build failure is
expected and is called out in the summary.

On macOS, use `mise` for .NET. Portable Shared builds and Windows-targeted
cross-compilation are agentic work. Running Windows Desktop tests, building the
full MSIX, installing a package, opening Game Bar, using touch/controller
input, and subjective UX review are different boundaries:

- Authorized Windows CI or a remote build is still automated evidence.
- The required remote MSIX dispatch runs from `main`, so it is evidence only
  for the exact reviewed commit after that commit is present on `main`. It is
  not evidence for an unmerged issue branch; record the full MSIX build as not
  run for that revision.
- Installation and interaction remain manual evidence.
- Do not trigger the manual Build MSIX workflow unless the user explicitly
  authorizes it.

See [Testing](TESTING.md) for the command and platform matrix.

## Pull requests and review

Every pull request must:

- start its title with `#<GitHub issue number>` and link that issue in the body;
  historical `TIE-n` aliases remain accepted for migrated issues;
- summarize the accepted scope;
- list exact automated checks and results;
- identify config, IPC, localization, packaging, or migration risk;
- link any deferred manual validation issue;
- update living documentation when behavior or contracts change.

The `pr-policy` check accepts a GitHub issue number or historical TIE alias only as an ASCII prefix at the very
start of the visible pull request title, followed by an ASCII space or the end
of the title, for example `#75 Require issue metadata`. Body-only tokens,
Markdown or HTML content, placeholders such as `TIE-`, lowercase variants, and
control or Unicode characters adjacent to the identifier do not pass. The check reads GitHub metadata without external tracker credentials. It runs from the trusted base
revision on `pull_request_target` and never checks out or executes fork code.
The main branch requires the `pr-policy` check. Preserve this merge gate when
changing repository protection settings.

For every ready (non-draft) pull request, the same `pr-policy` job also requires
exactly one top-level `Independent review` section containing:

```text
- Review session: `/root/<fresh-review-session>`
- Reviewed commit SHA: `<40-character-lowercase-sha>`
- Reviewed tree SHA: `<40-character-lowercase-tree-sha>`
- Review result: no findings
```

The trusted workflow fetches GitHub's authoritative rendered `body_html` and
accepts only a genuinely top-level rendered H2 followed by top-level rendered
list fields. It does not attempt to reinterpret raw Markdown, so headings or
fields hidden in code, comments, collapsed HTML, blockquotes, or nested lists
cannot satisfy the check. The workflow also resolves the live head commit's tree
through the base repository's pull-request commits API, which keeps fork checks
within the read-only base-repository token boundary. The recorded commit and tree
must match that live head exactly. A push triggers the policy again and
invalidates stale evidence, so any content change requires the implementing
session to rerun verification and automatically start a new clean-context
review. Draft pull requests enforce the issue-reference title but defer review-evidence
enforcement until `ready_for_review`.

The only automatic exception is a pull request authored by
`dependabot[bot]`, from a `dependabot/` branch in this repository. Forks,
similarly named bots, and other automation must provide an issue reference like any
other contributor.

When implementation and automated verification are complete:

1. Commit every intended change on the GitHub issue branch.
2. Confirm `git status --short` is empty, then record the immutable commit SHA,
   its tree SHA, and automated evidence on the GitHub issue.
3. Move the issue to In Review.
4. Automatically start a separate review session with no inherited
   conversation history. Do not use the implementation session as the sole
   reviewer.
5. Give the reviewer only the GitHub issue and acceptance criteria, repository
   instructions, and the exact commit SHA to inspect. The reviewer resolves the
   tree from that commit and does not review a mutable working-tree diff. Do not
   prime it with the implementation session's reasoning or conclusions.
6. The review session reads the relevant code and tests independently and
   reports findings ordered by severity with file and line evidence. It does
   not edit the work unless it is later assigned a separate implementation
   task.
7. Record the review session identity, inspected commit and tree SHAs, findings
   (including an explicit no-findings result), and disposition in a GitHub
   comment.

For every review finding:

- fix an in-scope correctness problem on the current issue and return it to In
  Progress while the fix is active;
- create a sub-issue for expanded scope or an independently shippable
  follow-up;
- add blocker relations when the follow-up must land before the current issue
  or gate can complete;
- when a new blocker is added, move the current issue to Backlog and do not
  resume implementation or review until every blocker is Done;
- link the review thread or summarize the decision on the GitHub issue.

After any content change, commit it, rerun the required automated verification,
and automatically start another new clean-context review session. The earlier
reviewer context must not be reused. Repeat until the latest review has no
unresolved findings and its reviewed tree SHA matches the proposed final tree.

If the available tooling cannot start a separate clean-context session, keep
the issue in In Review, record the blocker, and request the missing capability.
Do not substitute self-review by the implementation session.

After merge, confirm every blocker is Done and the resulting source tree SHA
matches the tree approved by the latest independent review. Record the
merge/commit and final CI evidence before moving the issue to Done. Reopened
work returns to In Progress with the reason recorded.

## Manual acceptance

Manual acceptance is deliberately deferred so it cannot hold up agentic work.
It begins only after the corresponding automated hardening gate is Done.

Manual issues must record:

- artifact and source commit;
- OS, architecture, Game Bar, package, and relevant hardware versions;
- exact checklist and observed result;
- screenshots/logs where useful;
- a linked Bug issue for each failure.

Do not implement fixes inside a manual acceptance issue. Create a Bug
sub-issue, relate it as a blocker, and return the affected gate to the
appropriate active state.

## Releases

The automated integrated-release gate depends on the automated gates from the
layout, widget, editor, and delivery workstreams. It intentionally does not wait
for their interactive checks.

The final release gate depends on:

- the automated release candidate;
- Layout Platform manual migration acceptance;
- Widget Experience manual Game Bar acceptance;
- Live Grid Editor manual usability acceptance.

Release approval identifies the final commit and artifacts, dispositions all
release-blocking defects, updates GitHub Projects status and repository milestones, and only
then publishes through the normal release workflow.

For `main`, the merge-blocking GitHub checks are `build-and-test` and
`pr-policy`, with strict branch freshness. Pull requests are required,
administrators are included, conversations must be resolved, and force pushes
and deletion are disabled.

The read-only `Release Request` workflow starts a release from `main`. Its
successful completion triggers the privileged `Publish Release` workflow,
which runs trusted default-branch workflow code. The required jobs are
`verify-release`, both platform instances of `build-msix`, and
`publish-release`. These are encoded as `needs` dependencies:

```text
verify-release
  -> build-msix (x64)
  -> build-msix (ARM64)
  -> publish-release
```

The request must contain a valid ASCII SemVer prefixed with `v` and originate
from the current `main` SHA. `publish-release` has the only write permission and
cannot run unless verification plus both signed Release MSIX artifacts succeed.
It rechecks `main` immediately before and after atomically creating the tag,
then removes its tag and any partial release if publication fails so a clean
retry remains possible. The legacy tag-triggered
`.github/workflows/release.yml` is retired and must remain disabled, preventing
historical tags from executing historical publishing logic.

Branch protection is GitHub repository state and cannot be committed. The
desired state is in `.github/main-branch-protection.json`. Apply it with:

```bash
gh api --method PUT repos/Tien-Lam/LaunchDeck/branches/main/protection \
  --input .github/main-branch-protection.json
```

After repository transfer, settings restoration, or required-check renaming,
an operator must reapply that file and verify:

```bash
gh api repos/Tien-Lam/LaunchDeck/branches/main/protection
gh api repos/Tien-Lam/LaunchDeck/branches/main/protection/required_status_checks
gh api repos/Tien-Lam/LaunchDeck/actions/workflows --paginate \
  --jq '.workflows[] | select(.path == ".github/workflows/release.yml") | .state'
```

The protection response must show strict contexts `build-and-test` and
`pr-policy`, required pull requests and conversation resolution, admin
enforcement, and no force pushes or deletion. The legacy workflow response must
be `disabled_manually`. Record any settings correction on the active GitHub
delivery issue. Do not dispatch `Release Request` until the applicable final
GitHub release gate authorizes publishing.

## GitHub issue routing

Contributors and maintainers create work directly in GitHub Issues. Triage each issue into the project board with its workstream, milestone, labels, owner, parent gate and native dependencies. Keep the discussion and status on that issue through implementation, review and completion.
