# Backend CI Phase 2 — Stage A implementation plan

Scope: CI and test infrastructure only. No production code, fixture behavior,
assertions, Stage B fixes, commits, pushes or remote workflow execution.

- [x] Audit current Auth classes and dependency isolation; record per-class evidence.
- [x] Retrieve historical artifacts if available; distinguish measurements from estimates.
- [x] Partition reviewed class groups with six-shard LPT scheduling and fail-closed coverage.
- [x] Share shard count across dynamic matrix, runners and aggregate report validation.
- [x] Extend timings, job/phase reports and helper regression coverage.
- [x] Evaluate build/cache/media/template choices without changing fixture behavior.
- [x] Validate helper tests, actionlint, current assembly discovery and targeted isolated subsets.
- [x] Review diff and document mapping, limitations and benchmark instructions.

Independent ownership: isolation audit; reporting helpers; evidence retrieval;
parent owns planning, workflow, configuration, sharding and final integration.
Use the subagent-driven-development and writing-plans workflows; user instruction
overrides skill suggestions to commit. Main checkout was clean at 86830a2.

Ruling: preserve independent project builds pending measured artifact tradeoff;
do not introduce database templates without runtime evidence. Separate runners
preserve existing xUnit serialization and own independent PostgreSQL clusters.

Validation: 37 helper tests, actionlint, six discovery filters and67 targeted integration cases passed. Real historical artifact replay retains11 failures. Full six-runner benchmark remains UNVERIFIED. No Stage B edits.
