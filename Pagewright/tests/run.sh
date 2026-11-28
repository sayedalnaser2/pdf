#!/usr/bin/env bash
# Builds everything, runs the in-process tests, then validates the generated PDFs with independent tools.
set -euo pipefail
cd "$(dirname "$0")/.."
OUT="${1:-$(mktemp -d)}"
dotnet build src/Pagewright -c Release --nologo -v q            # builds both netstandard2.0 and net8.0
dotnet run --project tests/Pagewright.Tests -c Release -- "$OUT" tests/assets
python3 tests/validate.py "$OUT"
