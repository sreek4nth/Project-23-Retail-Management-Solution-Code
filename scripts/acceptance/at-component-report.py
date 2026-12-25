#!/usr/bin/env python3
"""W6-4: AT-01..AT-10 component evidence from TRX test results.

Usage: at-component-report.py <at-map.json> <trx> [<trx> ...]

Writes a Markdown table to stdout. For each scenario it counts the mapped
tests that passed, failed or did not run in THIS result set.

Component status per row (never an acceptance result):
  COMPONENT_PASS     every mapped test ran and passed
  COMPONENT_FAIL     a mapped test failed or errored
  COMPONENT_PARTIAL  some mapped tests did not run (e.g. CI-only tests on a laptop)
  NO_AUTOMATED_TEST  nothing is mapped (the row needs people, hardware or samples)
The AT acceptance column is always NOT_RUN: the integrated run needs approved
customer samples, witnesses and signed disposition. This script cannot change that.

Exit 1 when a mapped class has no tests at all in the results (the map is out of
date) or a mapped test failed; exit 0 otherwise.
"""
import json
import sys
import xml.etree.ElementTree as ET

NS = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}


def load_results(paths):
    """Return {class short name: {"passed": n, "failed": n, "notrun": n}}."""
    by_class = {}
    for path in paths:
        root = ET.parse(path).getroot()
        test_class = {}
        for ut in root.findall("t:TestDefinitions/t:UnitTest", NS):
            method = ut.find("t:TestMethod", NS)
            if method is not None:
                test_class[ut.attrib["id"]] = method.attrib.get("className", "").split(".")[-1]
        for res in root.findall("t:Results/t:UnitTestResult", NS):
            cls = test_class.get(res.attrib.get("testId"), "")
            if not cls:
                # Fallback: Namespace.Class.Method(args)
                parts = res.attrib.get("testName", "").split("(")[0].split(".")
                cls = parts[-2] if len(parts) >= 2 else ""
            outcome = res.attrib.get("outcome", "")
            bucket = by_class.setdefault(cls, {"passed": 0, "failed": 0, "notrun": 0})
            if outcome == "Passed":
                bucket["passed"] += 1
            elif outcome in ("Failed", "Error", "Timeout", "Aborted"):
                bucket["failed"] += 1
            else:
                bucket["notrun"] += 1
    return by_class


def main(argv):
    if len(argv) < 2:
        print(__doc__, file=sys.stderr)
        return 2
    with open(argv[0], encoding="utf-8") as fh:
        scenarios = json.load(fh)["scenarios"]
    results = load_results(argv[1:])
    exit_code = 0
    out = [
        "## AT-01..AT-10 component evidence (synthetic, automated)",
        "",
        "Component evidence only. AT acceptance stays NOT_RUN until the integrated run with approved",
        "customer samples, witnesses and signed disposition.",
        "",
        "| AT | Mapped classes | Passed | Failed | Not run | Component status | AT acceptance |",
        "|---|---|---|---|---|---|---|",
    ]
    problems = []
    for sc in scenarios:
        passed = failed = notrun = 0
        for cls in sc["classes"]:
            r = results.get(cls)
            if r is None:
                problems.append(f"{sc['id']}: no tests found for class {cls} (map out of date?)")
                continue
            passed += r["passed"]
            failed += r["failed"]
            notrun += r["notrun"]
        if not sc["classes"]:
            status = "NO_AUTOMATED_TEST"
        elif failed:
            status = "COMPONENT_FAIL"
        elif notrun or any(c not in results for c in sc["classes"]):
            status = "COMPONENT_PARTIAL"
        else:
            status = "COMPONENT_PASS"
        if failed:
            exit_code = 1
        out.append(f"| {sc['id']} | {len(sc['classes'])} | {passed} | {failed} | {notrun} | {status} | NOT_RUN |")
    out.append("")
    out.append("### Not covered by automated tests")
    out.append("")
    for sc in scenarios:
        for item in sc.get("not_covered", []):
            out.append(f"- {sc['id']}: {item}")
    if problems:
        exit_code = 1
        out.append("")
        out.append("### Map problems")
        out.append("")
        out.extend(f"- {p}" for p in problems)
    print("\n".join(out))
    return exit_code


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))
