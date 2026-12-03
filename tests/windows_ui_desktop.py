"""Run a WinForms test process on its own Windows desktop."""
import ctypes
from ctypes import wintypes as w
import msvcrt
import os
import subprocess
import tempfile
import uuid


class StartupInfo(ctypes.Structure):
    _fields_ = [
        ("cb", w.DWORD), ("reserved", w.LPWSTR), ("desktop", w.LPWSTR), ("title", w.LPWSTR),
        ("x", w.DWORD), ("y", w.DWORD), ("width", w.DWORD), ("height", w.DWORD),
        ("columns", w.DWORD), ("rows", w.DWORD), ("fill", w.DWORD), ("flags", w.DWORD),
        ("show", w.WORD), ("reserved_size", w.WORD), ("reserved_data", w.LPVOID),
        ("stdin", w.HANDLE), ("stdout", w.HANDLE), ("stderr", w.HANDLE),
    ]


class ProcessInfo(ctypes.Structure):
    _fields_ = [("process", w.HANDLE), ("thread", w.HANDLE), ("pid", w.DWORD), ("tid", w.DWORD)]


def run_gui_test(args, cwd, timeout=120):
    user = ctypes.WinDLL("user32", use_last_error=True)
    kernel = ctypes.WinDLL("kernel32", use_last_error=True)
    user.CreateDesktopW.argtypes = [w.LPCWSTR, w.LPCWSTR, w.LPVOID, w.DWORD, w.DWORD, w.LPVOID]
    user.CreateDesktopW.restype = w.HANDLE
    user.CloseDesktop.argtypes = [w.HANDLE]
    kernel.CreateProcessW.argtypes = [w.LPCWSTR, w.LPWSTR, w.LPVOID, w.LPVOID, w.BOOL, w.DWORD,
                                      w.LPVOID, w.LPCWSTR, ctypes.POINTER(StartupInfo), ctypes.POINTER(ProcessInfo)]
    kernel.CloseHandle.argtypes = [w.HANDLE]
    kernel.WaitForSingleObject.argtypes = [w.HANDLE, w.DWORD]
    kernel.WaitForSingleObject.restype = w.DWORD
    kernel.TerminateProcess.argtypes = [w.HANDLE, w.UINT]
    kernel.GetExitCodeProcess.argtypes = [w.HANDLE, ctypes.POINTER(w.DWORD)]
    name = "XiaoluUiTest_" + uuid.uuid4().hex
    desktop = user.CreateDesktopW(name, None, None, 0, 0x01FF, None)
    if not desktop:
        raise ctypes.WinError(ctypes.get_last_error())
    child = ProcessInfo()
    try:
        with open(os.devnull, "rb") as stdin, tempfile.TemporaryFile() as log:
            for stream in (stdin, log):
                os.set_inheritable(stream.fileno(), True)
            output = msvcrt.get_osfhandle(log.fileno())
            start = StartupInfo(cb=ctypes.sizeof(StartupInfo), desktop="WinSta0\\" + name,
                                flags=0x0100, stdin=msvcrt.get_osfhandle(stdin.fileno()), stdout=output, stderr=output)
            cmd = ctypes.create_unicode_buffer(subprocess.list2cmdline([str(arg) for arg in args]))
            if not kernel.CreateProcessW(str(args[0]), cmd, None, None, True, 0x08000000, None, str(cwd),
                                         ctypes.byref(start), ctypes.byref(child)):
                raise ctypes.WinError(ctypes.get_last_error())
            result = kernel.WaitForSingleObject(child.process, int(timeout * 1000))
            if result == 258:
                kernel.TerminateProcess(child.process, 1)
                kernel.WaitForSingleObject(child.process, 5000)
            log.seek(0)
            print(log.read().decode("utf-8", errors="replace"), end="", flush=True)
            if result == 258:
                raise subprocess.TimeoutExpired(args, timeout)
            code = w.DWORD()
            if result != 0 or not kernel.GetExitCodeProcess(child.process, ctypes.byref(code)):
                raise ctypes.WinError(ctypes.get_last_error())
            if code.value:
                raise subprocess.CalledProcessError(code.value, args)
    finally:
        if child.process and kernel.WaitForSingleObject(child.process, 0) == 258:
            kernel.TerminateProcess(child.process, 1)
            kernel.WaitForSingleObject(child.process, 5000)
        for handle in (child.thread, child.process):
            if handle:
                kernel.CloseHandle(handle)
        user.CloseDesktop(desktop)
