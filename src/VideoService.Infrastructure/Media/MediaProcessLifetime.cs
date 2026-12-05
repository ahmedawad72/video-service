using System.ComponentModel;
using System.Diagnostics;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
namespace VideoService.Infrastructure.Media;


internal sealed class MediaProcessLifetime : IDisposable
{
    private readonly SafeFileHandle? handle;

    public MediaProcessLifetime()
    {
        if (!OperatingSystem.IsWindows()) 
            return;
        handle = CreateJobObjectW(nint.Zero, null);
      
        if (handle.IsInvalid) 
        {
            handle.Dispose();
            throw new Win32Exception(Marshal.GetLastWin32Error()); 
        }
        
        var limits = new WindowsJobLimits
        {
            Basic = new WindowsJobBasicLimits { LimitFlags = 0x2000 }
        };
        
        if (!SetInformationJobObject(handle, 9, ref limits, (uint)Marshal.SizeOf<WindowsJobLimits>()))
        { 
            var error = Marshal.GetLastWin32Error(); 
            handle.Dispose(); 
            throw new Win32Exception(error);
        }
    }

    public void Attach(Process process)
    {
        if (handle is null) 
            return;
      
        if (process.HasExited)
            return;
        
        if (AssignProcessToJobObject(handle, process.SafeHandle)) 
            return;
        
        var error = Marshal.GetLastWin32Error();
        if (process.HasExited) return;

        if (!process.HasExited)
            process.Kill(entireProcessTree: true);
      
        process.WaitForExit();
        throw new Win32Exception(error);
    }

    public void Dispose() 
        => handle?.Dispose();

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafeFileHandle CreateJobObjectW(nint attributes, string? name);

    [DllImport("kernel32.dll", SetLastError = true)]
    
    [return: MarshalAs(UnmanagedType.Bool)]
    
    private static extern bool SetInformationJobObject(SafeFileHandle job, int informationClass, ref WindowsJobLimits info, uint length);
    
    [DllImport("kernel32.dll", SetLastError = true)]
    
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool AssignProcessToJobObject(SafeFileHandle job, SafeProcessHandle process);
}
