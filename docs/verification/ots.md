# OTS Verification Evidence

This document describes the overall Off-The-Shelf (OTS) verification strategy for the AgentKit repository.

## Overview

The OTS items this repository depends on fall into two groups, each verified in the way that suits
it. `Microsoft.Extensions.AI.Abstractions`, `Microsoft.Extensions.AI`, `Microsoft.Agents.AI`,
`Microsoft.Agents.AI.Abstractions`,
`Microsoft.Copilot.SDK` and `OllamaSharp` are runtime libraries with no self-validation CLI; per
`software-items.md` each is verified through AgentKit's own integration tests, which build and invoke
real agents, session options, permission handlers, scripted runtime sessions and provider reports
and observe that the required functionality behaves as required. `Microsoft.Copilot.SDK` is also
exercised against the real Copilot runtime by the opt-in live Copilot suite, which is supplementary
evidence outside the trace matrix. `CanvasNet`, `HelpCards` and `FileScope` are runtime libraries verified the same way.
Every OTS tool is a build-and-verify pipeline tool that never ships,
verified through a combination of self-validation CLI flags (where the tool provides a `--validate`
or equivalent self-test mode) and pipeline-evidence-based verification (where a passing CI pipeline
run, having produced and validated the expected output at each stage, constitutes proof that the
tool executed correctly). Each runtime item's verification document
(`docs/verification/ots/{ots-name}.md`) and each tool's verification document
(`docs/verification/ots/tools/{tool-name}.md`) records the detailed approach and named test scenarios.

## Runtime OTS Items

| OTS Item | Verification Approach |
| ------------------------------------- | ---------------------------------------------------------------------------- |
| CanvasNet | AgentKit tests: images built in-test, read, cropped, drawn and compared |
| FileScope | AgentKit tests: real files, links and hard links read through scopes; the sign-in identity of a home |
| HelpCards | AgentKit tests reading the filtered drawing help through the diagram help tool |
| Microsoft.Agents.AI | AgentKit integration tests building an agent from an IChatClient |
| Microsoft.Agents.AI.Abstractions | AgentKit tests running, streaming and serializing the Copilot agent |
| Microsoft.Copilot.SDK | AgentKit tests over the session seam; opt-in live suite as supplementary evidence |
| Microsoft.Extensions.AI | AgentKit tests running a real function-invocation loop and pipeline builder |
| Microsoft.Extensions.AI.Abstractions | AgentKit integration tests building and invoking guarded tools |
| OllamaSharp | AgentKit tests: real client on loopback; reports read, num_ctx on the wire |

## OTS Tools

| OTS Tool | Verification Approach |
| --- | --- |
| ApiMark | Pipeline evidence: FileAssert assertions on the generated API reference |
| BuildMark | Self-validation CLI suite plus pipeline evidence via build-notes document |
| CanvasNet Tool | Self-validation CLI suite plus pipeline evidence via the README picture checks |
| FileAssert | Self-validation CLI suite plus transitive evidence from document assertions |
| LintMark | Self-validation CLI suite in the quality-checks job |
| PrintMark | Pipeline evidence: FileAssert assertions on each generated PDF document, compiled with `--strict` |
| ReqStream | Self-validation CLI suite plus pipeline evidence via --enforce traceability |
| ReviewMark | Self-validation CLI suite plus pipeline evidence via review plan/report |
| SarifMark | Self-validation CLI suite plus pipeline evidence via SARIF markdown report |
| SbomMark | Self-validation CLI suite plus pipeline evidence via package verification, checks, and FileAssert |
| SonarMark | Self-validation CLI suite plus pipeline evidence via SonarCloud report |
| SonarScanner | Pipeline evidence: FileAssert check of the submitted analysis task (no self-validation) |
| SysML2Tools | Self-validation CLI suite plus pipeline evidence via lint and rendered SVGs |
| TextLint | Self-validation CLI suite in the quality-checks job |
| VersionMark | Self-validation CLI suite plus pipeline evidence via version data |
| xUnit | Self-validation via discovery, execution, and TRX reporting of tests |
| YamlLint | Self-validation CLI suite in the quality-checks job |
