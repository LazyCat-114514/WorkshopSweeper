"""Create a small, self-contained fake Steam environment for manual/UI testing.

Usage: python tools/make_ui_fixture.py <target-dir>
Example: python tools/make_ui_fixture.py C:\\temp\\ws-ui-test
The target directory is recreated. Only use it on a throwaway path.
"""
from __future__ import annotations

import json
import shutil
import sys
from pathlib import Path


def write(path: Path, text: str) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    path.write_text(text, encoding="utf-8")


def fill(path: Path, size: int, seed: int = 1) -> None:
    path.parent.mkdir(parents=True, exist_ok=True)
    pattern = bytes(((i * 37 + seed * 17) % 251 for i in range(4096)))
    with path.open("wb") as fh:
        remaining = size
        while remaining > 0:
            chunk = pattern[: min(len(pattern), remaining)]
            fh.write(chunk)
            remaining -= len(chunk)


def esc(path: str) -> str:
    return path.replace("\\", "\\\\")


def main() -> int:
    if len(sys.argv) != 2:
        print(__doc__)
        return 2

    root = Path(sys.argv[1]).resolve()
    if root == Path(root.anchor) or root.name in {"Temp", "Windows", "Users"}:
        raise SystemExit(f"Refusing to recreate suspicious target: {root}")
    if root.exists():
        shutil.rmtree(root)

    main_root = root / "steam-main"
    lib2 = root / "steam-library"
    data_root = root / "app-data"
    (main_root / "steamapps" / "workshop" / "content").mkdir(parents=True)
    (lib2 / "steamapps" / "workshop" / "content").mkdir(parents=True)
    data_root.mkdir(parents=True)

    write(main_root / "steamapps" / "libraryfolders.vdf", f'''"libraryfolders"
{{
    "0"
    {{
        "path" "{esc(str(main_root))}"
        "label" ""
        "apps" {{ "9001" "1" "9003" "1" }}
    }}
    "1"
    {{
        "path" "{esc(str(lib2))}"
        "label" ""
        "apps" {{ "9002" "1" }}
    }}
}}
''')

    def appmanifest(lib: Path, app_id: str, name: str) -> None:
        write(lib / "steamapps" / f"appmanifest_{app_id}.acf", f'''"AppState"
{{
    "appid" "{app_id}"
    "name" "{name}"
    "StateFlags" "4"
}}
''')

    def acf(lib: Path, app_id: str, installed: list[str], details: list[str]) -> None:
        def entries(ids: list[str], with_details: bool) -> str:
            chunks = []
            for mod_id in ids:
                if with_details:
                    chunks.append(f'''        "{mod_id}"
        {{
            "manifest" "1"
            "timeupdated" "1790000000"
            "timetouched" "0"
            "subscribedby" "10001"
        }}''')
                else:
                    chunks.append(f'''        "{mod_id}"
        {{
            "size" "1024"
            "timeupdated" "1790000000"
            "manifest" "1"
        }}''')
            return "\n".join(chunks)

        write(lib / "steamapps" / "workshop" / f"appworkshop_{app_id}.acf", f'''"AppWorkshop"
{{
    "appid" "{app_id}"
    "WorkshopItemsInstalled"
    {{
{entries(installed, False)}
    }}
    "WorkshopItemDetails"
    {{
{entries(details, True)}
    }}
}}
''')

    def subscriptions(app_id: str, mod_ids: list[str]) -> None:
        entries = []
        for idx, mod_id in enumerate(mod_ids):
            entries.append(f'''    "{idx}"
    {{
        "publishedfileid" "{mod_id}"
        "time_subscribed" "1790000000"
        "disabled_locally" "0"
    }}''')
        write(main_root / "userdata" / "10001" / "ugc" / f"{app_id}_subscriptions.vdf", f'''"subscribedfiles"
{{
    "appid" "{app_id}"
    "time_last_updated" "1797000000"
{chr(10).join(entries)}
}}
''')

    appmanifest(main_root, "9001", "Starlight Tactics")
    appmanifest(lib2, "9002", "Harbor Builder")
    appmanifest(main_root, "9003", "Tiny Demo")

    # 9001: 1101/1102 are subscribed, 1103 is in the ACF; 1201/1202/1203 are leftovers.
    acf(main_root, "9001", ["1101", "1102", "1103"], ["1101", "1102"])
    subscriptions("9001", ["1101", "1102"])
    c1 = main_root / "steamapps" / "workshop" / "content" / "9001"
    for protected in ("1101", "1102", "1103"):
        fill(c1 / protected / "data.bin", 2048)
    for name in ("assets", "gfx", "interface"):
        fill(c1 / "1201" / name / "panel.dds", 8192, seed=len(name))
    write(c1 / "1201" / "descriptor.mod", 'version="1.0"\nname="Nebula UI Overhaul"\nsupported_version="3.14.*"\n')
    fill(c1 / "1202" / "data.bin", 1_500_000, seed=3)
    write(c1 / "1202" / "readme.txt", "A leftover demo mod without metadata.\n")
    (c1 / "1203").mkdir(parents=True, exist_ok=True)

    # 9002: lives in the second library, has no subscription cache -> manifest fallback.
    acf(lib2, "9002", ["2101"], ["2101"])
    c2 = lib2 / "steamapps" / "workshop" / "content" / "9002"
    fill(c2 / "2101" / "data.bin", 2048)
    write(c2 / "2201" / "project.json", json.dumps({"title": "Seaside Lighting Pack", "type": "scene"}, ensure_ascii=False))
    fill(c2 / "2201" / "scene.pkg", 350_000, seed=5)
    fill(c2 / "2201" / "preview.jpg", 4096, seed=6)
    fill(c2 / "2202" / "assets" / "pack.bin", 2_500_000, seed=8)
    write(c2 / "2202" / "config.json", '{"name": "unused local metadata"}\n')

    # 9003: empty subscription cache (all unsubscribed), 3102 still protected by ACF.
    acf(main_root, "9003", ["3102"], ["3102"])
    subscriptions("9003", [])
    c3 = main_root / "steamapps" / "workshop" / "content" / "9003"
    fill(c3 / "3102" / "data.bin", 2048)
    fill(c3 / "3101" / "addon" / "content.bin", 80_000, seed=11)

    # Steam Input Configs are system config, not mods; must never be listed.
    fill(main_root / "steamapps" / "workshop" / "content" / "241100" / "9999" / "config.bin", 1024)

    print(f"Fixture ready: {root}")
    print(f"  --steam-root \"{main_root}\"")
    print(f"  --data-dir \"{data_root}\"")
    return 0


if __name__ == "__main__":
    raise SystemExit(main())
