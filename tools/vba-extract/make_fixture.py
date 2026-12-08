"""Создает синтетическую Excel-выгрузку для тестов (лист «Операции», как у I-OMS).

Запуск: python make_fixture.py <out.xlsx>
"""
import sys
from datetime import datetime

import openpyxl

HEADERS = [
    "Название источника", "Название приемника", "Время начала", "Время конца",
    "Продукт по источнику", "Продукт по приёмнику", "Источник", "Приемник",
    "UID операции", "Тег источника", "Тег приемника",
    "Ручной ввод массы (ист.)", "Ручной ввод массы (пр.)", "Массы по сменам",
]

ROWS = [
    ["Цех 1.Резервуар 1", "Цех 2.Установка", datetime(2026, 9, 30, 12, 1), datetime(2026, 9, 30, 16, 0),
     "Бензин", "Бензин", 100.5, 101.25, "{11111111-1111-1111-1111-111111111111}",
     "TAG:SRC:1", "TAG:DST:1", None, None, None],
    ["Цех 2.Установка", "Цех 3.Парк", datetime(2026, 9, 30, 16, 30), None,
     "Бензин", "Бензин", 50, None, "{22222222-2222-2222-2222-222222222222}",
     "TAG:DST:1", "TAG:SRC:2", None, 52.5, None],
    ["Цех 4.Парк", "Цех 1.Резервуар 1", datetime(2026, 10, 1, 8, 0), datetime(2026, 10, 1, 9, 0),
     "Дизель", "Дизель", 7.75, 7.9, "uid-3", "TAG:SRC:4", "TAG:SRC:1", None, None, "1: 7.75"],
]


def main() -> None:
    if len(sys.argv) != 2:
        print(__doc__)
        sys.exit(2)
    wb = openpyxl.Workbook()
    ws = wb.active
    ws.title = "Операции"
    ws.cell(1, 1, "служебная строка")
    ws.cell(4, 1, "Обработано 3 операций")
    for col, header in enumerate(HEADERS, start=2):
        ws.cell(5, col, header)
    for r, row in enumerate(ROWS, start=6):
        for c, value in enumerate(row, start=2):
            ws.cell(r, c, value)
    wb.save(sys.argv[1])
    print("ok", sys.argv[1])


if __name__ == "__main__":
    main()
