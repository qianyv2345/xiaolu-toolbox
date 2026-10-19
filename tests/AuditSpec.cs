using System;
using System.IO;
using System.Reflection;
using Xiaolu.Desktop;

internal static class AuditSpec {
    static int Main(){
        string directory=Path.GetFullPath("work/audit-log-test");Directory.CreateDirectory(directory);
        string stem=Path.Combine(directory,"run-audit-"+Guid.NewGuid().ToString("N"));
        using(var backend=new ResolveBackend(new Settings())){
            var type=typeof(ResolveBackend);var flags=BindingFlags.Instance|BindingFlags.NonPublic;
            type.GetField("logStem",flags).SetValue(backend,stem);backend.LogFile=stem+".txt";
            type.GetField("nextCleanup",flags).SetValue(backend,DateTime.MaxValue);
            string value=new string('测',20000)+"_LAST_FIELD";
            string json=Data.Serialize(Data.Map("requestId","test","paths",value));
            type.GetMethod("WriteLog",flags).Invoke(backend,new object[]{"AUDIT "+json});
            string stored=File.ReadAllText(backend.LogFile);int start=stored.IndexOf("AUDIT ",StringComparison.Ordinal)+6;
            if(start<6||Data.Text(Data.Parse(stored.Substring(start).Trim()),"paths")!=value)throw new Exception("Large audit record truncated or invalid JSON");
            if(!ResolveBackend.Payload.EndsWith(typeof(ResolveBackend).Assembly.ManifestModule.ModuleVersionId.ToString("N")))throw new Exception("Payload is not isolated by build");
        }
        Console.WriteLine("PASS: full Unicode audit record over 16000 characters and per-build payload isolation");return 0;
    }
}
