"""Exercise real drop-down windows on an isolated Windows desktop."""
import argparse
from pathlib import Path

from desktop_ui_build import build_spec, run_offline


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("--screenshots", type=Path, help="Optional parent folder for popup captures.")
    modes = ["native", "virtual96", "sim125", "sim150"]
    parser.add_argument("--modes", choices=modes, nargs="+", default=modes)
    options = parser.parse_args()
    for mode in options.modes:
        with build_spec("Xiaolu.Desktop.ComboPopupSpec", manifest=mode == "native") as executable:
            args = [executable, mode]
            if options.screenshots:
                target = options.screenshots.resolve() / mode
                target.mkdir(parents=True, exist_ok=True)
                args.append(target)
            run_offline(args)


if __name__ == "__main__":
    main()
