## CanvasNet Verification

This document provides the verification evidence for the `CanvasNet` OTS software item.

### Required Functionality

DemaConsulting.CanvasNet.Tool renders the diagram blocks of every release document through its Pandoc
filter, and draws and compares the README hero image.

### Verification Approach

CanvasNet is verified by its self-validation. The CI build-docs job runs
`dotnet canvasnet --validate --results artifacts/canvasnet-self-validation.trx` before the first
document is compiled, which exercises the built-in test suite and records the results for ReqStream.
Every Pandoc step of the job then runs the CanvasNet filter, and FileAssert checks each generated
document.

### Test Scenarios

#### CanvasNetTool_PandocFilter

**Scenario**: CanvasNet runs as a Pandoc filter on a document with diagram blocks.

**Expected**: The diagram blocks are rendered into the document.

**Requirement coverage**: `AgentControl-OTS-CanvasNet-PandocFilter`.

#### CanvasNetTool_RenderMermaid

**Scenario**: CanvasNet renders a Mermaid diagram.

**Expected**: The diagram is rendered.

**Requirement coverage**: `AgentControl-OTS-CanvasNet-PandocFilter`.

#### CanvasNetTool_RenderSvg

**Scenario**: CanvasNet renders a drawing to SVG.

**Expected**: A valid SVG is written.

**Requirement coverage**: `AgentControl-OTS-CanvasNet-PandocFilter`.

#### CanvasNetTool_RenderPng

**Scenario**: CanvasNet renders a drawing to PNG.

**Expected**: A valid PNG is written.

**Requirement coverage**: `AgentControl-OTS-CanvasNet-Render`.

#### CanvasNetTool_Compare

**Scenario**: CanvasNet compares two images against thresholds.

**Expected**: The comparison result matches the thresholds.

**Requirement coverage**: `AgentControl-OTS-CanvasNet-Render`.
