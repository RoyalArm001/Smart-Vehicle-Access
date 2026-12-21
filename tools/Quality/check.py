"""Check the source tree, artwork, prompt history and optionally the native CLI."""
import argparse
from pathlib import Path
import subprocess
import xml.etree.ElementTree as ET

ROOT = Path(__file__).resolve().parents[2]


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--native", type=Path)
    args = parser.parse_args()
    icons = sorted((ROOT / "src/Desktop/svg").glob("*.svg"))
    if not icons or any(not ET.parse(p).getroot().tag.endswith("svg") for p in icons):
        raise ValueError("Invalid SVG assets")
    project_count = 0
    for ext in ["csproj", "vcxproj", "pyproj"]:
        for proj in sorted(ROOT.rglob("*." + ext)):
            ET.parse(proj)
            project_count += 1
    prompts = sorted((ROOT / "prompts").glob("[0-9]*.md"))
    if len(prompts) < 3 or any(not p.read_text("utf-8").strip() for p in prompts):
        raise ValueError("Incomplete prompt archive")
    print(f"{len(icons)} SVGs, {len(prompts)} prompt files, {project_count} project files checked")
    if args.native:
        for value, expected in [(" ab-123 ", "AB123"), ("001 xy", "001XY"),
                                ("---", None), ("A/1", None), ("A"*33, None)]:
            result = subprocess.run([str(args.native.resolve()), value],
                                    capture_output=True, text=True, timeout=5)
            if (result.returncode, result.stdout.strip()) != (
                    2 if expected is None else 0, expected or ""):
                raise ValueError(f"Unexpected result for {value!r}")
        print("5 native cases passed")


if __name__ == "__main__":
    main()
