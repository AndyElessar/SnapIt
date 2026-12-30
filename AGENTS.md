# SnapIt

SnapIt is a snapshot testing library for .NET that is built on a source generator and is compatible with Native AOT.

## Principles (highest first)

1. **Accurate and reliable:** A snapshot must record the state accurately and completely. The result of each test run must be stable.
2. **Parallel execution:** SnapIt must fully support parallel tests.
3. **Native AOT compatible:** The library and the generated code must be compatible with Native AOT.
4. **Good DX:** The API must be intuitive, easy to use, and easy to extend. It must follow the conventions of the C# ecosystem.
5. **High performance:** Snapshot tests must be fast and must keep memory allocations to a minimum.

## Commits

- Write commit messages that follow [Conventional Commits](https://www.conventionalcommits.org/en/v1.0.0/).
- When the work is complete, start a subagent to review it. Do not commit work that a subagent has not reviewed.

## Docs

- Use the `ste80-humanizer` skill to write and check `README.md` and `src/docs/design.md`.
