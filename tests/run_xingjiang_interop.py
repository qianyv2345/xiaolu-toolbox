"""Exercise both production protocol-1 adapters with isolated files and a test receiver."""
import argparse
import importlib.util
import json
import subprocess
import sys
import tempfile
from pathlib import Path


def main():
    parser = argparse.ArgumentParser()
    parser.add_argument("peer", type=Path, help="Path to the peer's xiaolu_bridge.py")
    args = parser.parse_args()
    # Load the communication module only. The peer's GUI, database and ASR stay outside the test.
    sys.dont_write_bytecode = True
    spec = importlib.util.spec_from_file_location("xiaolu_test_peer", args.peer.resolve(strict=True))
    peer = importlib.util.module_from_spec(spec)
    sys.modules[spec.name] = peer
    spec.loader.exec_module(peer)
    root = Path(__file__).resolve().parents[1]
    (root / "work").mkdir(exist_ok=True)
    with tempfile.TemporaryDirectory(prefix="peer-interop-", dir=root / "work") as tmp:
        folder = Path(tmp)
        video, subtitle = folder / "12.mp4", folder / "12.srt"
        video.write_bytes(b"transport fixture")
        subtitle.write_text("1\n00:00:00,000 --> 00:00:01,000\n测试\n", encoding="utf-8")
        receipts = []

        def handoff(data):
            assert data["protocol"] == 1 and data["projectId"] == "isolated-p"
            assert data["projectName"] == "互通测试" and data["files"] == [str(video)]
            assert data["aspectHint"] == "16:9" and data["roughCutDir"] == "" and data["autoStart"] is False
            context = json.loads((folder / "context.json").read_text(encoding="utf-8-sig"))
            def notify(path):
                return peer.notify_xiaolu_outputs(project_name=data["projectName"], project_id=data["projectId"], output_dir=tmp,
                                                 files=[str(path)], port=context["xiaoluPort"])
            ok, detail = notify(subtitle)
            assert ok, detail
            missing, _ = notify(folder / "missing.srt")
            assert not missing, "missing explicit file acknowledged"
            receipts.append(str(subtitle))

        server = peer.XingJiangBridgeServer(on_handoff=handoff, get_status=lambda: {}, bridge_file=folder / "peer.json")
        port = server.start()
        try:
            assert port > 0
            subprocess.run([sys.executable, root / "tests/run_update.py", "--peer-roundtrip", str(port), tmp],
                           cwd=root, timeout=90, check=True)
            assert receipts == [str(subtitle)]
        finally:
            server.stop()
    print("PASS independent adapters, exact files, missing-file rejection and required project ID")


if __name__ == "__main__":
    main()
