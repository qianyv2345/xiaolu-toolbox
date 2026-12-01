from pathlib import Path
import subprocess
import sys

root = Path(__file__).resolve().parents[1]
work = root / "work/window-management-qa"
work.mkdir(parents=True, exist_ok=True)
exe = work / "WindowManagementSpec.exe"
compiler = r"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe"
subprocess.run([
    compiler, "/nologo", "/platform:x64", "/main:WindowManagementSpec", f"/out:{exe}",
    "/reference:System.Windows.Forms.dll", "/reference:System.Drawing.dll", "/reference:System.Web.Extensions.dll",
    "/reference:System.IO.Compression.dll", "/reference:System.IO.Compression.FileSystem.dll",
    f"/win32manifest:{root/'src/desktop/app.manifest'}",
    *map(str, sorted((root / "src/desktop").glob("*.cs"))),
    *map(str, sorted((root / "src/connectors/jianying").glob("*.cs"))),
    str(root / "tests/WindowManagementSpec.cs"), str(root / "tests/WindowManagerProductSpec.cs")
], check=True)
if sys.argv[1:] != ["compile"]:
    subprocess.run([str(exe), *(sys.argv[1:] or ["native"]), str(work)], check=True, cwd=root)
