"""docs/images/*.svg を作り直す。  python3 docs/images/src/make_screens.py"""

import pathlib

import dialogs
import tour
import windows

OUT = pathlib.Path(__file__).resolve().parent.parent

for make in windows.ALL + dialogs.ALL + tour.ALL:
    name, svg = make()
    (OUT / name).write_text(svg, encoding="utf-8", newline="\n")
    print(name, len(svg))
