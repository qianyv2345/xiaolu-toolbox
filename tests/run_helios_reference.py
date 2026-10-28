from pathlib import Path
import subprocess
import uuid
import zipfile

root = Path(__file__).resolve().parents[1]
output = root / 'work/HeliosReferenceSpec.exe'
output.parent.mkdir(parents=True, exist_ok=True)
subprocess.run([
    r'C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe',
    '/nologo', '/platform:x64', '/reference:System.Web.Extensions.dll',
    '/main:Xiaolu.Desktop.HeliosReferenceSpec', f'/out:{output}',
    *[str(root / file) for file in [
        'src/desktop/SettingsFile.cs', 'src/desktop/HeliosDownloads.cs',
        'src/desktop/HeliosReferenceStore.cs', 'tests/HeliosDownloadsSpec.cs',
        'tests/HeliosReferenceSpec.cs',
    ]],
], check=True)
subprocess.run([str(output), str(root / ('work/reference-store-' + uuid.uuid4().hex[:10]))], check=True)

# Minimal compressed XLSX exercises real browser File + ZIP/XML parsing.
with zipfile.ZipFile(root / 'work/reference-browser-fixture.xlsx', 'w', zipfile.ZIP_DEFLATED) as archive:
    archive.writestr('xl/workbook.xml', '<workbook xmlns:r="http://schemas.openxmlformats.org/officeDocument/2006/relationships"><sheets><sheet name="道具表" r:id="rId1"/></sheets></workbook>')
    archive.writestr('xl/_rels/workbook.xml.rels', '<Relationships><Relationship Id="rId1" Target="worksheets/sheet1.xml"/></Relationships>')
    archive.writestr('xl/worksheets/sheet1.xml', '<worksheet><sheetData><row><c r="A1" t="inlineStr"><is><t>道具名称</t></is></c><c r="B1" t="inlineStr"><is><t>出现集数</t></is></c></row><row><c r="A2" t="inlineStr"><is><t>杯子</t></is></c><c r="B2" t="inlineStr"><is><t>1-1</t></is></c></row></sheetData></worksheet>')
