from pathlib import Path
import subprocess
root=Path(__file__).resolve().parents[1]
output=root/'work/explorer-spec.exe'
output.parent.mkdir(parents=True,exist_ok=True)
import uuid
# Compile the real implementation with a unique test-only pipe, so a running
# toolbox cannot receive fixture media or compete with the test listener.
isolated=root/'work/ExplorerImport.isolated.cs'
source=(root/'src/desktop/ExplorerImport.cs').read_text(encoding='utf-8-sig')
assert source.count('XiaoluToolbox_Import_v1_')==1
isolated.write_text(source.replace('XiaoluToolbox_Import_v1_','XiaoluToolbox_Test_'+uuid.uuid4().hex+'_'),encoding='utf-8-sig')
subprocess.run([r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe','/nologo','/platform:x64',f'/out:{output}',str(isolated),str(root/'tests/ExplorerImportSpec.cs')],check=True)
subprocess.run([str(output)],check=True,cwd=root)
