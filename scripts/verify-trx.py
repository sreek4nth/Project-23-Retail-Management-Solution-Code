#!/usr/bin/env python3
"""W1 B3: fail CI unless every test in the TRX files executed and passed.

Usage: verify-trx.py <trx> [<trx> ...]
Prints totals; exits 1 on any failure, error or not-executed (skipped) test.
"""
import sys
import xml.etree.ElementTree as ET

NS = {"t": "http://microsoft.com/schemas/VisualStudio/TeamTest/2010"}


def main(paths):
    if not paths:
        print("no TRX files given", file=sys.stderr)
        return 1
    total = {"total": 0, "executed": 0, "passed": 0, "failed": 0, "error": 0, "notExecuted": 0}
    for path in paths:
        counters = ET.parse(path).getroot().find("t:ResultSummary/t:Counters", NS)
        for key in total:
            total[key] += int(counters.attrib.get(key, 0))
    print(" ".join(f"{k}={v}" for k, v in total.items()))
    ok = (total["total"] > 0 and total["failed"] == 0 and total["error"] == 0
          and total["notExecuted"] == 0 and total["executed"] == total["passed"] == total["total"])
    print("RESULT: PASS (every test executed and passed)" if ok else "RESULT: FAIL")
    return 0 if ok else 1


if __name__ == "__main__":
    sys.exit(main(sys.argv[1:]))