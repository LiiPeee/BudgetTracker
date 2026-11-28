"""Resume a cobertura do relatório Cobertura e falha se o total cair abaixo do mínimo.

Uso: python coverage.py <coverage.cobertura.xml> <mínimo em %>
"""
import os
import sys
import xml.etree.ElementTree as ET


def main(path: str, minimum: float) -> int:
    root = ET.parse(path).getroot()
    total = float(root.get("line-rate")) * 100

    lines = ["| Projeto | Linhas | Ramos |", "|---|---|---|"]
    for package in sorted(root.iter("package"), key=lambda p: p.get("name")):
        lines.append(f"| {package.get('name')} | {float(package.get('line-rate')) * 100:.1f}% | {float(package.get('branch-rate')) * 100:.1f}% |")
    lines.append(f"| **Total** | **{total:.1f}%** | **{float(root.get('branch-rate')) * 100:.1f}%** |")

    report = "\n".join(lines)
    print(report)
    summary = os.environ.get("GITHUB_STEP_SUMMARY")
    if summary:
        with open(summary, "a", encoding="utf-8") as file:
            file.write("## Cobertura\n\n" + report + "\n")

    if total < minimum:
        print(f"Coverage {total:.1f}% is below the minimum of {minimum:.1f}%.", file=sys.stderr)
        return 1
    return 0


if __name__ == "__main__":
    sys.exit(main(sys.argv[1], float(sys.argv[2])))
