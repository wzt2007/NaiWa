using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Threading;
using System.Threading.Tasks;
namespace Naiwa {
    public static class PetRecycle {
        [DllImport("shell32.dll",CharSet=CharSet.Unicode,PreserveSig=false)]static extern void SHCreateItemFromParsingName(string path,IntPtr context,ref Guid iid,out IShellItem item);
        internal static Task Run(string path,EatSnapshot approved,Config config){var done=new TaskCompletionSource<bool>();var thread=new Thread(()=>{
            IShellItem item=null;IFileOperation operation=null;
            try{var actual=EatSnapshot.Capture(path,config);if(actual.Hash!=approved.Hash||actual.Directory!=approved.Directory)throw new IOException("确认期间文件或目录内容发生了变化，请重新选择。");
                Guid iid=new Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE");SHCreateItemFromParsingName(path,IntPtr.Zero,ref iid,out item);operation=(IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(new Guid("3AD05575-8857-4850-9277-11B85BDB8E09")));
                // Request recycle, record Windows undo, stop on error. The sink vetoes non-recycling deletes.
                operation.SetOperationFlags(0x00080000|0x00100000|0x00000400|0x00000004|0x00000040|0x20000000);
                var sink=new RecycleSink();operation.DeleteItem(item,sink);operation.PerformOperations();bool aborted;operation.GetAnyOperationsAborted(out aborted);if(aborted||!sink.Recycled||File.Exists(path)||Directory.Exists(path))throw new IOException("未确认文件已进入回收站；请核对原文件和回收站。不会自动重试。");done.SetResult(true);
            }catch(Exception e){done.SetException(e);}finally{try{if(operation!=null)Marshal.FinalReleaseComObject(operation);}catch{}try{if(item!=null)Marshal.FinalReleaseComObject(item);}catch{}}
        }){IsBackground=true,Name="Pet recycle file"};thread.SetApartmentState(ApartmentState.STA);thread.Start();return done.Task;}
        [ComImport,Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]interface IShellItem {
            void BindToHandler(IntPtr context,ref Guid handler,ref Guid iid,out IntPtr value);
            void GetParent(out IShellItem parent);void GetDisplayName(uint kind,out IntPtr name);void GetAttributes(uint mask,out uint attributes);void Compare(IShellItem other,uint hints,out int order);
        }
        [ComImport,Guid("947AAB5F-0A5C-4C13-B4D6-4BF7836FC9F8"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]interface IFileOperation {
            void Advise(IntPtr sink,out uint cookie);void Unadvise(uint cookie);void SetOperationFlags(uint flags);void SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)]string text);void SetProgressDialog(IntPtr dialog);void SetProperties(IntPtr properties);void SetOwnerWindow(IntPtr owner);
            void ApplyPropertiesToItem([MarshalAs(UnmanagedType.Interface)]object item);void ApplyPropertiesToItems([MarshalAs(UnmanagedType.IUnknown)]object items);
            void RenameItem([MarshalAs(UnmanagedType.Interface)]object item,[MarshalAs(UnmanagedType.LPWStr)]string name,IntPtr sink);void RenameItems([MarshalAs(UnmanagedType.IUnknown)]object items,[MarshalAs(UnmanagedType.LPWStr)]string name);
            void MoveItem([MarshalAs(UnmanagedType.Interface)]object item,[MarshalAs(UnmanagedType.Interface)]object folder,[MarshalAs(UnmanagedType.LPWStr)]string name,IntPtr sink);void MoveItems([MarshalAs(UnmanagedType.IUnknown)]object items,[MarshalAs(UnmanagedType.Interface)]object folder);
            void CopyItem([MarshalAs(UnmanagedType.Interface)]object item,[MarshalAs(UnmanagedType.Interface)]object folder,[MarshalAs(UnmanagedType.LPWStr)]string name,IntPtr sink);void CopyItems([MarshalAs(UnmanagedType.IUnknown)]object items,[MarshalAs(UnmanagedType.Interface)]object folder);
            void DeleteItem(IShellItem item,IFileOperationProgressSink sink);void DeleteItems([MarshalAs(UnmanagedType.IUnknown)]object items);
            void NewItem([MarshalAs(UnmanagedType.Interface)]object folder,uint attributes,[MarshalAs(UnmanagedType.LPWStr)]string name,[MarshalAs(UnmanagedType.LPWStr)]string template,IntPtr sink);void PerformOperations();void GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)]out bool aborted);
        }
        [ComVisible(true),Guid("04B0F1A7-9490-44BC-96E1-4296A31252E2"),InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]public interface IFileOperationProgressSink {
            [PreserveSig]int StartOperations();[PreserveSig]int FinishOperations(int result);
            [PreserveSig]int PreRenameItem(uint flags,IntPtr item,[MarshalAs(UnmanagedType.LPWStr)]string name);[PreserveSig]int PostRenameItem(uint flags,IntPtr item,[MarshalAs(UnmanagedType.LPWStr)]string name,int result,IntPtr created);
            [PreserveSig]int PreMoveItem(uint flags,IntPtr item,IntPtr folder,[MarshalAs(UnmanagedType.LPWStr)]string name);[PreserveSig]int PostMoveItem(uint flags,IntPtr item,IntPtr folder,[MarshalAs(UnmanagedType.LPWStr)]string name,int result,IntPtr created);
            [PreserveSig]int PreCopyItem(uint flags,IntPtr item,IntPtr folder,[MarshalAs(UnmanagedType.LPWStr)]string name);[PreserveSig]int PostCopyItem(uint flags,IntPtr item,IntPtr folder,[MarshalAs(UnmanagedType.LPWStr)]string name,int result,IntPtr created);
            [PreserveSig]int PreDeleteItem(uint flags,IntPtr item);[PreserveSig]int PostDeleteItem(uint flags,IntPtr item,int result,IntPtr created);
            [PreserveSig]int PreNewItem(uint flags,IntPtr folder,[MarshalAs(UnmanagedType.LPWStr)]string name);[PreserveSig]int PostNewItem(uint flags,IntPtr folder,[MarshalAs(UnmanagedType.LPWStr)]string name,[MarshalAs(UnmanagedType.LPWStr)]string template,uint attributes,int result,IntPtr created);
            [PreserveSig]int UpdateProgress(uint total,uint done);[PreserveSig]int ResetTimer();[PreserveSig]int PauseTimer();[PreserveSig]int ResumeTimer();
        }
        [ComVisible(true),ClassInterface(ClassInterfaceType.None)]public sealed class RecycleSink:IFileOperationProgressSink {
            internal bool Recycled;
            public int StartOperations(){return 0;}public int FinishOperations(int result){return 0;}
            public int PreRenameItem(uint f,IntPtr i,string n){return 0;}public int PostRenameItem(uint f,IntPtr i,string n,int r,IntPtr c){return 0;}
            public int PreMoveItem(uint f,IntPtr i,IntPtr d,string n){return 0;}public int PostMoveItem(uint f,IntPtr i,IntPtr d,string n,int r,IntPtr c){return 0;}
            public int PreCopyItem(uint f,IntPtr i,IntPtr d,string n){return 0;}public int PostCopyItem(uint f,IntPtr i,IntPtr d,string n,int r,IntPtr c){return 0;}
            public int PreDeleteItem(uint f,IntPtr i){return (f&0x80)!=0?0:unchecked((int)0x80004004);}
            public int PostDeleteItem(uint f,IntPtr i,int r,IntPtr c){Recycled=r>=0&&c!=IntPtr.Zero;return 0;}
            public int PreNewItem(uint f,IntPtr d,string n){return 0;}public int PostNewItem(uint f,IntPtr d,string n,string t,uint a,int r,IntPtr c){return 0;}
            public int UpdateProgress(uint t,uint d){return 0;}public int ResetTimer(){return 0;}public int PauseTimer(){return 0;}public int ResumeTimer(){return 0;}
        }
    }
}
