#!/usr/bin/env python3
"""Compatibility entry point for the builder shipped beside Passage.Routing."""

from pathlib import Path
import runpy


builder = Path(__file__).resolve().parents[2] / "Passage.Routing" / "Tools" / "build-global-land-index.py"
runpy.run_path(str(builder), run_name="__main__")
