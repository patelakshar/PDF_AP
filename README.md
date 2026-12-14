# PDF_AP — Standalone Best-of-3 Engineering PDF Extraction Engine (CLI + Web)

**`PDF_AP`** is a high-speed standalone **.NET 11** extraction engine, CLI (`PDF_AP.Cli`), and lightweight web workbench (`PDF_AP.Web`) designed for complex 300–400+ page engineering PDFs (Piping Material Specifications, Branch Matrices, API 610 Datasheets, A1/A0 CAD Drawings, and Scanned/Handwritten Forms).

It fuses the strongest capabilities of **3 toolkits** into one deterministic-first, Best-of-3 routing pipeline — **0 Python runtime dependencies required.**

---

## Best-of-3 Extraction Flowchart

```mermaid
flowchart TD
    IN["Input PDF Document"] --> TRI["PdfHealthInspector + Batched Poppler pdftotext"]
    TRI --> PARA["Parallel Page Workers (CPU / 2)"]

    PARA --> DIG{"Has Clean Digital Letters?"}
    DIG -->|"Yes"| L2D["VisualWordBuilder + StrikeDetector"]
    L2D --> A610{"API-610 Form Gutter (1..N)?"}
    A610 -->|"Yes"| OUT610["Api610DatasheetExtractor"]
    A610 -->|"No"| V2D["Vector2DGridExtractor"]
    V2D -->|"Bounded Vector Grid"| BAND["Per-Band Active Vertical Columns"]
    V2D -->|"Twin Ledger / Mixed Layout"| XYCUT["XY-Cut + ShouldAllowVerticalSplit + Two-Zone"]
    V2D -->|"Borderless Compact Matrix"| ANCH["Compact Code Column Anchor Re-Split"]

    OUT610 & BAND & XYCUT & ANCH --> GATE["WordConservationGate + PageQualityAuditor"]
    DIG -->|"No (Scanned / CID Corrupt / Low Conservation)"| OCR["OpenCvFastAnalyzer (Deskew + Colored/Dark Strikes)"]

    GATE -->|"Quality >= 92 and Conservation >= 96%"| AG["AlignmentGuard + CorrectionApplier"]
    GATE -->|"Flagged / Missing Words / Smashed Cells"| OCR

    OCR --> ROUTE{"SplitBestOf3RegionExtractor"}
    ROUTE -->|"Bordered Table Cells"| P1["PaddleSplitOcrEngine (Crop Rec-Only Batch)"]
    ROUTE -->|"Borderless Lines"| P2["PaddleSplitOcrEngine (Det + Rec)"]
    ROUTE -->|"Dense Multi-Col Table / CAD Panel"| P3["PaddleVlClient (PaddleOCR-VL-1.8 GGUF OTSL)"]
    ROUTE -->|"Checkboxes / Handwriting / Complex Form"| P4["ChandraClient (Chandra OCR-2 via Ollama/vLLM)"]

    P1 & P2 & P3 & P4 --> REC["WordConservationGate + Strike Re-Attach"]
    REC --> AG
    AG --> EXP["OutputExporter (.xlsx, .csv, .md, .audit.json)"]
```

---

## Why `PDF_AP` Separates Every Complex Table Cleanly

1. **Per-Band Vertical Resolution + Universal Anti-Misalignment:**
   - **Left-Edge Anchoring:** Clusters true column starts rather than letting wide subtitle rows swallow adjacent columns.
   - **Smart `ShouldAllowVerticalSplit`:** Separates twin side-by-side tables drawn on full-width ledger lines (e.g., `Design limits` vs. `Branch connections`, `Alternative Material Description` vs. `Alternative Piping Components`) without tearing single wide component tables (`Item | MESC | 15..600`) in half.
   - **Prose Box Guard:** Rejects partial corner boxes that clip prose horizontally.
   - **Compact Matrix Code Splitting:** Re-splits tight 4–5 char code runs (`5001S | 5011S | 5021S`, `D65N | D66N | D67N`) when aligned under column headers.
2. **Strikethrough Precision (`~~deleted~~`):**
   - Combines vector paths (`CrossesTextMidBand`), sloped CAD strikeouts, PDF `/StrikeOut` annotations, and OpenCV HSV red/blue/black stroke detection, plus row-level consistency across columns.
3. **Split Classic PaddleOCR (`PaddleSplitOcrEngine`):**
   - Uses OpenCV morphological line detection to crop bordered table cells and feed **only `PaddleOcrRecognizer`** in batches — skipping slow `cls` and `SLANet` layout heuristics.
4. **Targeted VLM Escalation (Only on Flagged Regions):**
   - **Tables/CAD panels:** `PaddleOCR-VL-1.8-GGUF` (`llama-server`) with OTSL `<fcel>/<ecel>/<lcel>/<ucel>/<xcel>/<nl>` grid decoding.
   - **Forms/Handwriting/Checkboxes:** `Chandra OCR-2` (`chandra_vllm` / Ollama `ahmgam/chandra-ocr-2:q3`).

---

## Verified Local Benchmarks & Tests

- **46-Page Complex Piping Spec Package (`All pdfs.. .pdf`):**
  - Completed in **2,675 ms** (`--profile local`)
  - **Average Word Conservation:** `100.0%`
  - **Average Quality Score:** `100.0 / 100`
  - **Flagged Pages:** `0 / 46`
- **Automated Test Suite (`PDF_AP.Tests`):** **21 / 21 xUnit tests passing** (`0 Warnings, 0 Errors`).

---

## Quick Start

### Prerequisites
- **[.NET 11 SDK](https://dotnet.microsoft.com/download)** (`11.0.100` or newer)

### CLI Usage
```bash
git clone https://github.com/patelakshar/PDF_AP.git
cd PDF_AP
dotnet restore PDF_AP.sln

# Inspect available local engines & optional VLM endpoints
dotnet run --project PDF_AP.Cli -- check-engines

# Generate & extract a 3-page mixed synthetic demo PDF
dotnet run --project PDF_AP.Cli -- demo --out ./output/demo

# Extract any PDF (profiles: smart | local | vl | chandra)
dotnet run --project PDF_AP.Cli -- extract path/to/file.pdf --profile smart --out ./output/run1

# Export without struck-through revisions
dotnet run --project PDF_AP.Cli -- extract path/to/file.pdf --exclude-struck --out ./output/clean

# Run all 21 automated tests
dotnet test PDF_AP.sln
```

### Lightweight Web UI (`PDF_AP.Web`)
```bash
dotnet run --project PDF_AP.Web
```
Serves an interactive browser UI on **http://127.0.0.1:5055** with live engine status, upload & route tracing, preloaded `.audit.json` job inspection, quality scores, and `.xlsx` / `.csv` / `.md` / `.audit.json` downloads.

---

## Optional VLM Endpoints

`PDF_AP` runs fast offline extraction cleanly with **zero external servers** using NuGet `PdfPig`, `OpenCvSharp4`, and `Sdcb.PaddleOCR`. To enable optional Stage-3 escalation on scanned/handwritten pages:

- **PaddleOCR-VL-1.8-GGUF (`llama-server`):** Default endpoint `http://127.0.0.1:8118/v1` (override via `--vl-url`).
- **Chandra OCR-2 (`Ollama` or `vLLM`):** Default endpoint `http://127.0.0.1:8000/v1` or Ollama auto-discovery `http://127.0.0.1:11434` (`ollama pull ahmgam/chandra-ocr-2:q3`, override via `--chandra-url`).
- **Poppler `pdftotext`:** Optional (`brew install poppler` on macOS) for independent batched word-count auditing (`--no-poppler` to disable).

---

## Repository Structure

```text
PDF_AP/
├── PDF_AP.sln                                  # .NET 11 solution
├── README.md                                   # Documentation & Best-of-3 flowchart
├── .gitignore                                  # Ignores bin/obj, output/, PDFs & secrets
├── PDF_AP.Core/                                # Core extraction library
│   ├── Local/                                  # Vector2DGridExtractor, Api610DatasheetExtractor, StrikeDetector, AlignmentGuard, PageQualityAuditor, OpenCvFastAnalyzer, PopplerBatchAuditor
│   ├── Paddle/                                 # PaddleSplitOcrEngine, PaddleVlClient, StructuredTableParser
│   ├── Chandra/                                # ChandraClient (Ollama / chandra_vllm)
│   ├── Pipeline/                               # UnifiedPdfExtractor, SplitBestOf3RegionExtractor, OutputExporter, CorrectionApplier
│   └── Models/                                 # ExtractionModels & Audit schemas
├── PDF_AP.Cli/                                 # CLI runner (extract, check-engines, demo, inspect-page)
├── PDF_AP.Web/                                 # Minimal API web dashboard & static UI
└── PDF_AP.Tests/                               # 21 xUnit tests (Vector 2D, API-610, Strike, Self-Healing)
```

---

## Companion Web Platform

For the full ASP.NET Core MVC workspace with SQLite database persistence, interactive inline cell editing, and self-learning SQLite Correction Memory, see **[LT-Done](https://github.com/patelakshar/LT-Done)**.
