using System.Runtime.InteropServices;
namespace VideoService.Infrastructure.Media;

[StructLayout(LayoutKind.Sequential)]
internal struct WindowsJobLimits
{
    public WindowsJobBasicLimits Basic;
    public WindowsIoCounters Io;
    public nuint ProcessMemoryLimit;
    public nuint JobMemoryLimit;
    public nuint PeakProcessMemoryUsed;
    public nuint PeakJobMemoryUsed;
}
