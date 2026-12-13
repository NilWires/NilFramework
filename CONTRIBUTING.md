# Contributing

NilFramework is under active development and its interfaces still change.
Open an issue before starting anything larger than a fix, so the work is not
lost to a change already under way.

## Reporting a problem

Give the board profile, the commit or package version, the build
configuration (Debug or Release), and the smallest program that shows the
problem. Say which [validation level](docs/reference/validation.md) it was
seen at: CPU model, SDK build, or a physical board (with its wiring).

Security problems are reported privately; see [SECURITY.md](SECURITY.md).

## Changes

- Project prose is in English: documentation, comments, diagnostics and
  commit messages.
- User instructions live in `docs/guides/`, contracts and status in
  `docs/reference/`. Dated measurements keep their date, configuration
  and scope.
- A statement that something works names what ran: a CPU model, a build
  against the vendor SDK, or a physical board. One does not stand for another.
- Tools that users run are written in C#. Tests, CI and build scripts may be
  Python.
- Test output, builds and tool caches stay outside the repository.

## Checks

The CI workflow is `.github/workflows/core-framework.yml`. The same steps run
on a development computer with

```text
python tooling/run-ci-locally.py --output <folder outside the repository>
```

Run it, or the suite your change touches (`--suite`), before sending a
change. Tests that need a vendor SDK's headers or a physical board are not
part of it; say in the change which of them you ran.
