"""Generate the bundled static Chinese weights from the pinned Noto source.

Run with Python and fonttools installed. Runtime and CI builds use the committed
TTF files and do not require Python. The original OFL notices remain in each font.
"""
from pathlib import Path
from fontTools.ttLib import TTFont
from fontTools.varLib.instancer import instantiateVariableFont


def main():
    directory = Path(__file__).resolve().parents[1] / "src/HardwareDashboard.UI/Assets/Fonts"
    for weight, style in [(400, "Regular"), (500, "Medium"), (600, "SemiBold")]:
        font = TTFont(directory / "NotoSansCJKsc-VF.ttf")
        instantiateVariableFont(font, {"wght": weight}, inplace=True)
        names = {
            1: "TuringInsight CJK", 2: style,
            3: f"TuringInsightCJK-{style}-1", 4: f"TuringInsight CJK {style}",
            6: f"TuringInsightCJK-{style}", 16: "TuringInsight CJK", 17: style,
        }
        for record in font["name"].names:
            if record.nameID in names:
                record.string = names[record.nameID].encode(record.getEncoding())
        font["OS/2"].usWeightClass = weight
        font["OS/2"].fsSelection &= ~((1 << 5) | (1 << 6))
        if weight == 400:
            font["OS/2"].fsSelection |= 1 << 6
        font["head"].macStyle &= ~1
        destination = directory / f"TuringInsightCJK-{style}.ttf"
        font.save(destination)
        print(destination.name)


if __name__ == "__main__":
    main()
