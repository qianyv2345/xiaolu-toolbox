"""Exercise the script overlay and episode preview on a private Windows desktop."""
import argparse
from pathlib import Path

from desktop_ui_build import build_spec, run_offline


def main():
    modes = ("native", "virtual96", "sim125", "sim150")
    parser = argparse.ArgumentParser()
    parser.add_argument("--modes", nargs="+", choices=modes + ("sim175", "sim200"), default=modes,
                        help="The sim modes set UI scale in a 96-DPI process")
    parser.add_argument("--screenshots", type=Path, help="Optional folder for PrintWindow captures")
    options = parser.parse_args()

    for native in (True, False):
        group = [mode for mode in options.modes if (mode == "native") == native]
        if not group:
            continue
        with build_spec("Xiaolu.Desktop.ScriptOverlayLayoutSpec", manifest=native, recording=False) as exe:
            for mode in group:
                args = [exe, exe.parent / mode, mode]
                if options.screenshots:
                    args.append(options.screenshots.resolve() / mode)
                run_offline(args)


if __name__ == "__main__":
    main()
