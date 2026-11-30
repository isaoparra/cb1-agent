# Writes the CB1 lighting OUTPUT report (0x24) with a new color.
# Usage: powershell -ExecutionPolicy Bypass -File cb1-led-test.ps1 [-Rgb 0000FF] [-Index 4]
param([int]$Index = 4, [string]$Rgb = "0000FF")
$src = @"
using System; using System.Runtime.InteropServices; using Microsoft.Win32.SafeHandles;
public static class L {
 [DllImport("kernel32.dll", SetLastError=true, CharSet=CharSet.Unicode)] public static extern SafeFileHandle CreateFile(string n,uint a,uint s,IntPtr sa,uint c,uint f,IntPtr t);
 [DllImport("hid.dll", SetLastError=true)] public static extern bool HidD_SetOutputReport(SafeFileHandle h, byte[] b, int l);
 [DllImport("kernel32.dll", SetLastError=true)] public static extern bool WriteFile(SafeFileHandle h, byte[] b, int l, out int w, IntPtr o);
}
"@
Add-Type $src
$dev = Get-PnpDevice -PresentOnly | ? { $_.InstanceId -match '^HID\\VID_36E6&PID_8001&MI_01&COL01' } | select -First 1
$sym = '\\?\' + ($dev.InstanceId -replace '\\','#') + '#{4d1e55b2-f16f-11cf-88cb-001111000030}'
$h = [L]::CreateFile($sym, [uint32]3221225472, 3, [IntPtr]::Zero, 3, 0, [IntPtr]::Zero)
if ($h.IsInvalid) { "Cannot open the device for writing: " + [Runtime.InteropServices.Marshal]::GetLastWin32Error(); exit 1 }
$hex = "24 20 00 FF 00 08 00 00 00 00 00 00 FF 00 00 FF FF 00 00 FF 00 00 FF FF 00 00 FF 00 00 00 FF 00 FF 00 FF FF FF 00 02 00 08 08 0A"
$b = New-Object byte[] 64
$i = 0; foreach ($x in $hex.Split(' ')) { $b[$i++] = [Convert]::ToByte($x, 16) }
$b[2] = [Convert]::ToByte($Rgb.Substring(0,2),16); $b[3] = [Convert]::ToByte($Rgb.Substring(2,2),16); $b[4] = [Convert]::ToByte($Rgb.Substring(4,2),16)
$b[38] = $Index
"Sending: " + [BitConverter]::ToString($b, 0, 44)
$w = 0
if ([L]::WriteFile($h, $b, 64, [ref]$w, [IntPtr]::Zero)) { "WriteFile OK ($w bytes)" } else { "WriteFile failed: " + [Runtime.InteropServices.Marshal]::GetLastWin32Error()
  if ([L]::HidD_SetOutputReport($h, $b, 64)) { "HidD_SetOutputReport OK" } else { "HidD_SetOutputReport failed: " + [Runtime.InteropServices.Marshal]::GetLastWin32Error() } }
$h.Close()
