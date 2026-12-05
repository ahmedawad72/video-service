using System.Runtime.InteropServices;
namespace VideoService.Infrastructure.Media;

[StructLayout(LayoutKind.Sequential)]
internal struct WindowsIoCounters
{
    public ulong ReadOperationCount;
    public ulong WriteOperationCount;
    public ulong OtherOperationCount;
    public ulong ReadTransferCount;
    public ulong WriteTransferCount;
    public ulong OtherTransferCount;
}
