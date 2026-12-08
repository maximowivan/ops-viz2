"""Dump VBA modules and sheet structure from the Excel workbook.

Usage: python extract_vba.py <xlsm> <out_dir>
Writes one .bas/.cls/.frm per module and a summary.txt with sheet names,
used ranges and headers of the first rows.
"""
import os
import sys
from collections import Counter

from oletools.olevba import VBA_Parser


def sanitize(name: str) -> str:
    bad = '\\/:*?"<>|'
    return "".join("_" if c in bad else c for c in name)


def dump_vba(path: str, out_dir: str) -> None:
    os.makedirs(out_dir, exist_ok=True)
    vba = VBA_Parser(path)
    if not vba.detect_vba_macros():
        print("VBA не найдены")
        return
    rows = []
    seen = Counter()
    for (_, _, vba_filename, vba_code) in vba.extract_macros():
        if vba_code is None:
            continue
        seen[vba_filename] += 1
        suffix = "" if seen[vba_filename] == 1 else f"_{seen[vba_filename]}"
        name = sanitize(vba_filename) + suffix
        ext = os.path.splitext(name)[1].lower()
        if ext not in (".bas", ".cls", ".frm", ".frx"):
            name += ".bas"
        out = os.path.join(out_dir, name)
        with open(out, "w", encoding="utf-8", newline="\n") as f:
            f.write(vba_code.replace("\r\n", "\n").replace("\r", "\n"))
        rows.append((vba_filename, len(vba_code.splitlines()), out))
    with open(os.path.join(out_dir, "summary.txt"), "w", encoding="utf-8") as f:
        f.write("Модули VBA:\n")
        for name, lines, out in rows:
            f.write(f"  {name:40s} {lines:6d} строк  {os.path.basename(out)}\n")
        print("Модули:", len(rows))


def dump_sheets(path: str, out_dir: str) -> None:
    import openpyxl

    wb = openpyxl.load_workbook(path, read_only=True, data_only=True, keep_vba=True)
    lines = ["Листы книги:"]
    for ws in wb.worksheets:
        lines.append(f"\n=== {ws.title} ({ws.max_row}x{ws.max_column}) ===")
        for row in ws.iter_rows(min_row=1, max_row=min(6, ws.max_row), values_only=True):
            cells = [str(c).replace("\n", " ")[:40] if c is not None else "" for c in row]
            lines.append(" | ".join(cells))
    lines.append("\nИменованные диапазоны:")
    for name, dn in wb.defined_names.items():
        lines.append(f"  {name} -> {dn.value}")
    out = os.path.join(out_dir, "sheets.txt")
    with open(out, "w", encoding="utf-8") as f:
        f.write("\n".join(lines))
    print("Листы:", len(wb.worksheets))


def main() -> None:
    if len(sys.argv) != 3:
        print(__doc__)
        sys.exit(2)
    path, out_dir = sys.argv[1], sys.argv[2]
    dump_vba(path, out_dir)
    dump_sheets(path, out_dir)


if __name__ == "__main__":
    main()
