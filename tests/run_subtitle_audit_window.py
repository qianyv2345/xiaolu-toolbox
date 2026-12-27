"""Exercise the episode audit window with fake subtitle snapshots on a private desktop."""
import argparse
from pathlib import Path

from desktop_ui_build import build_spec, run_offline


def main():
    parser = argparse.ArgumentParser()
    modes = ["native", "virtual96", "sim125", "sim150"]
    parser.add_argument("--modes", choices=modes + ["sim200"], nargs="+", default=modes)
    parser.add_argument("--screenshots", type=Path)
    options = parser.parse_args()
    for mode in options.modes:
        with build_spec("Xiaolu.Desktop.SubtitleAuditWindowSpec", manifest=mode in ("native", "sim200")) as exe:
            args = [exe, mode]
            if options.screenshots:
                folder = options.screenshots.resolve() / mode
                folder.mkdir(parents=True, exist_ok=True)
                args.append(folder)
            run_offline(args)


if __name__ == "__main__":
    main()
