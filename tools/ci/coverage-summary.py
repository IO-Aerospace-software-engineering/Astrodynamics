import json
import os
import shutil
import sys
import xml.etree.ElementTree as ET
from datetime import datetime, timezone
from pathlib import Path


def count_lines(root: ET.Element) -> tuple[int, int]:
    """The covered and valid lines of a Cobertura report, each source line counted once.

    Microsoft.CodeCoverage lists a line under every method that holds it (a lambda, a field initializer of several
    constructors), and its lines-valid attribute counts each listing; a line is covered when any listing has a hit.
    Coverlet lists each line once, so the count equals its attributes."""
    hits: dict[tuple[str, int], bool] = {}
    for cls in root.iter("class"):
        filename = cls.get("filename")
        for line in cls.iter("line"):
            key = (filename, int(line.get("number")))
            hits[key] = hits.get(key, False) or int(line.get("hits")) > 0
    return sum(hits.values()), len(hits)


def summarize(results: Path, output: Path, commit: str) -> None:
    reports = list(results.glob("*/*.cobertura.xml"))
    if len(reports) != 1:
        raise SystemExit(f"Expected one Cobertura report in {results}, found {len(reports)}")
    report = reports[0]
    root = ET.parse(report).getroot()
    packages = [package.get("name") for package in root.findall("packages/package")]
    if packages != ["IO.Astrodynamics.Net"]:
        raise SystemExit(f"Expected coverage for IO.Astrodynamics.Net, found {packages}")

    covered, total = count_lines(root)
    if not (total > 0 and 0 <= covered <= total):
        raise SystemExit(f"Invalid line counts in {report}: {covered} covered out of {total}")

    rate = round(100 * covered / total, 2)
    measured = datetime.fromtimestamp(int(root.attrib["timestamp"]), timezone.utc)
    run_id = os.getenv("GITHUB_RUN_ID")
    summary = {
        "lineCoverage": rate,
        "linesCovered": covered,
        "linesTotal": total,
        "commit": commit,
        "measuredAt": measured.isoformat(timespec="seconds"),
        "source": "github-actions" if run_id else "local",
    }
    if run_id:
        summary["runUrl"] = (
            f"{os.environ['GITHUB_SERVER_URL']}/{os.environ['GITHUB_REPOSITORY']}/actions/runs/{run_id}"
        )

    output.mkdir(parents=True, exist_ok=True)
    shutil.copyfile(report, output / "coverage.cobertura.xml")
    (output / "coverage.json").write_text(json.dumps(summary, indent=2) + "\n", encoding="utf-8")

    result = f".NET line coverage **{rate:g}%** ({covered:,} of {total:,} lines)"
    print(result.replace("**", ""))
    step_summary = os.getenv("GITHUB_STEP_SUMMARY")
    if step_summary:
        with Path(step_summary).open("a", encoding="utf-8") as stream:
            stream.write(f"{result}\n")


if __name__ == "__main__":
    results_dir, output_dir, source_commit = sys.argv[1:]
    summarize(Path(results_dir), Path(output_dir), source_commit)
