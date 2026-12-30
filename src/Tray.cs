// Asks a CD/DVD drive whether its tray is open, using the drive's own MECHANISM STATUS
// command. (Windows' media commands answer "open" for a closed, empty drive too.)
// This only asks a question: nothing is ever written to a disc.
using System;
using System.ComponentModel;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;

namespace DiscCopyHelper
{
    static class Tray
    {
        [StructLayout(LayoutKind.Sequential)]
        struct PassThrough   // SCSI_PASS_THROUGH_DIRECT
        {
            public ushort Length;
            public byte ScsiStatus, PathId, TargetId, Lun, CdbLength, SenseInfoLength, DataIn;
            public uint DataTransferLength, TimeOutValue;
            public IntPtr DataBuffer;
            public uint SenseInfoOffset;
            [MarshalAs(UnmanagedType.ByValArray, SizeConst = 16)] public byte[] Cdb;
        }

        [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
        static extern SafeFileHandle CreateFile(string name, uint access, uint share, IntPtr security, uint disposition, uint flags, IntPtr template);

        [DllImport("kernel32.dll", SetLastError = true)]
        static extern bool DeviceIoControl(SafeFileHandle device, uint code, ref PassThrough input, int inputSize, ref PassThrough output, int outputSize, out int returned, IntPtr overlapped);

        /// drive is like "E:\". Returns false and sets error if the drive couldn't be asked.
        public static bool IsOpen(string drive, out string error)
        {
            error = null;
            const uint ReadWrite = 0xC0000000, ShareReadWrite = 3, OpenExisting = 3, ScsiPassThroughDirect = 0x4D014;
            using (var device = CreateFile(@"\\.\" + drive.Substring(0, 2), ReadWrite, ShareReadWrite, IntPtr.Zero, OpenExisting, 0, IntPtr.Zero))
            {
                if (device.IsInvalid)
                {
                    error = drive + " open: " + new Win32Exception(Marshal.GetLastWin32Error()).Message;
                    return false;
                }
                var reply = Marshal.AllocHGlobal(8);
                try
                {
                    Marshal.Copy(new byte[8], 0, reply, 8);
                    var command = new PassThrough { CdbLength = 12, DataIn = 1, DataTransferLength = 8, TimeOutValue = 3, DataBuffer = reply, Cdb = new byte[16] };
                    command.Length = (ushort)Marshal.SizeOf(typeof(PassThrough));
                    command.Cdb[0] = 0xBD;   // MECHANISM STATUS
                    command.Cdb[9] = 8;      // length of the reply
                    int returned;
                    if (!DeviceIoControl(device, ScsiPassThroughDirect, ref command, command.Length, ref command, command.Length, out returned, IntPtr.Zero))
                        error = drive + " status: " + new Win32Exception(Marshal.GetLastWin32Error()).Message;
                    else if (command.ScsiStatus != 0)
                        error = drive + " status: the drive answered " + command.ScsiStatus;
                    else
                        return (Marshal.ReadByte(reply, 1) & 0x10) != 0;   // the "door open" flag
                    return false;
                }
                finally { Marshal.FreeHGlobal(reply); }
            }
        }
    }
}
