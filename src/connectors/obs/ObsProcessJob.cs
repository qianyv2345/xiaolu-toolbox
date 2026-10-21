using System;
using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
namespace Xiaolu.Obs {
    // Closing/crashing the owning toolbox also closes its private OBS descendants.
    internal sealed class ObsProcessJob:IDisposable {
        IntPtr handle;
        [StructLayout(LayoutKind.Sequential)]struct BasicLimits{internal long PerProcessTime,PerJobTime;internal uint Flags;internal UIntPtr MinWorkingSet,MaxWorkingSet;internal uint ActiveProcesses;internal UIntPtr Affinity;internal uint Priority,Scheduling;}
        [StructLayout(LayoutKind.Sequential)]struct IoCounters{internal ulong ReadOps,WriteOps,OtherOps,ReadBytes,WriteBytes,OtherBytes;}
        [StructLayout(LayoutKind.Sequential)]struct ExtendedLimits{internal BasicLimits Basic;internal IoCounters Io;internal UIntPtr ProcessMemory,JobMemory,PeakProcessMemory,PeakJobMemory;}
        [DllImport("kernel32.dll",CharSet=CharSet.Unicode,SetLastError=true)]static extern IntPtr CreateJobObject(IntPtr attributes,string name);
        [DllImport("kernel32.dll",SetLastError=true)]static extern bool SetInformationJobObject(IntPtr job,int type,ref ExtendedLimits info,uint length);
        [DllImport("kernel32.dll",SetLastError=true)]static extern bool AssignProcessToJobObject(IntPtr job,IntPtr process);
        [DllImport("kernel32.dll")]static extern bool CloseHandle(IntPtr value);
        internal ObsProcessJob(){handle=CreateJobObject(IntPtr.Zero,null);if(handle==IntPtr.Zero)throw new Win32Exception();var limits=new ExtendedLimits();limits.Basic.Flags=0x2000;if(!SetInformationJobObject(handle,9,ref limits,(uint)Marshal.SizeOf(limits))){int error=Marshal.GetLastWin32Error();Dispose();throw new Win32Exception(error);}}
        internal void Attach(Process process){if(!AssignProcessToJobObject(handle,process.Handle))throw new Win32Exception();}
        public void Dispose(){var value=handle;handle=IntPtr.Zero;if(value!=IntPtr.Zero)CloseHandle(value);}
    }
}
