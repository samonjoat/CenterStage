using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace CenterStage.WPF.Services;

internal sealed class OwnedIconHandle : SafeHandleZeroOrMinusOneIsInvalid
{
    public OwnedIconHandle(IntPtr handle) : base(true) => SetHandle(handle);
    protected override bool ReleaseHandle() => DestroyIcon(handle);
    [DllImport("user32.dll")]
    private static extern bool DestroyIcon(IntPtr icon);
}
