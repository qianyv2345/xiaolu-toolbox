"""Package the preserved Resolve v5.7 plugin without changing installed files."""
from pathlib import Path
import shutil
import zipfile

root = Path(__file__).resolve().parents[1]
source = root / "plugins/resolve"
out = root / "outputs/小鹿的妙妙工具箱_达芬奇版_v5.7"
out.mkdir(parents=True, exist_ok=True)
files = ["小鹿的妙妙工具箱.lua", "BatchMediaCopy.ps1", "Install.cmd", "Install.ps1", "README.txt"]
for name in files:
    shutil.copy2(source / name, out / name)
shutil.copy2(root / "assets/toolbox-icon.ico", out / "toolbox-icon.ico")
shutil.copy2(source / "README.txt", out / "使用说明.txt")
with zipfile.ZipFile(str(out) + ".zip", "w", zipfile.ZIP_DEFLATED) as archive:
    for name in files + ["toolbox-icon.ico", "使用说明.txt"]:
        archive.write(out / name, out.name + "/" + name)
print(out)
