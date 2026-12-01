from pathlib import Path
import subprocess

root = Path(__file__).resolve().parents[1]
output = root / "work/editing-tools-tests.exe"
output.parent.mkdir(exist_ok=True)
sources = sorted((root / "src/desktop").glob("*.cs"))
sources += sorted((root / "src/connectors/jianying").glob("*.cs"))
references = ["System.Windows.Forms", "System.Drawing", "System.Web.Extensions",
              "System.IO.Compression", "System.IO.Compression.FileSystem"]
subprocess.run([
    r"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe", "/nologo", "/platform:x64",
    "/main:EditingToolsSpec", f"/out:{output}", *[f"/reference:{name}.dll" for name in references],
    *map(str, sources), str(root / "tests/EditingToolsSpec.cs"),
], cwd=root, check=True)
subprocess.run([str(output), str(root / "work/editing-tools-journal-tests")], cwd=root, check=True)
