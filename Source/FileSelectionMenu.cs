using System;
using System.IO;
using System.Linq;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Windows.Forms;
using Microsoft.Win32;
namespace Naiwa {
    static class FileSelectionMenu {
        [DllImport("user32.dll")]static extern IntPtr GetForegroundWindow();
        internal static string MenuPath(string action){return @"Software\Classes\AllFilesystemObjects\shell\"+PetData.StartupEntry+".FilesV125."+(action=="eat"?"01":action=="pack"?"02":"03");}
        static string Command(string action){return "\""+Application.ExecutablePath+"\" --"+(action+"-selection")+" \"%1\"";}
        internal static void Register(bool enabled,Config config){
            foreach(string action in new[]{"eat","pack","sort"}){string path=MenuPath(action);if(enabled){using(var key=Registry.CurrentUser.CreateSubKey(path)){string label=PetInteractions.Name(config)+(action=="eat"?"，把它吃掉":action=="pack"?"，把这些打包带走":"，把这些收拾一下");key.SetValue("",label);key.SetValue("MUIVerb",label);key.SetValue("Icon",Application.ExecutablePath+",0");key.SetValue("Position","Top");key.SetValue("MultiSelectModel","Player");using(var command=key.CreateSubKey("command"))command.SetValue("",Command(action));}}else Registry.CurrentUser.DeleteSubKeyTree(path,false);}
            foreach(string kind in new[]{"AllFilesystemObjects","*","Directory"})foreach(string action in new[]{"Eat","pack","sort","Interaction.01","Interaction.02","Interaction.03"})Registry.CurrentUser.DeleteSubKeyTree(@"Software\Classes\"+kind+@"\shell\"+PetData.StartupEntry+"."+action,false);
        }
        internal static bool Registered(string action){using(var key=Registry.CurrentUser.OpenSubKey(MenuPath(action)+@"\command"))return key!=null&&Convert.ToString(key.GetValue(""))==Command(action);}
        internal static EatRequest Capture(string action,string anchor){anchor=Path.GetFullPath(anchor);var request=PetInteractions.Request(anchor);request.Action=action;object shell=null,windows=null;var candidates=new List<string[]>();var owners=new Dictionary<string,long>(StringComparer.OrdinalIgnoreCase);try{shell=Activator.CreateInstance(Type.GetTypeFromProgID("Shell.Application"));windows=((dynamic)shell).Windows();int count=(int)((dynamic)windows).Count;for(int i=0;i<count;i++){object window=null;try{window=((dynamic)windows).Item(i);ReadSelection(window,anchor,candidates,owners);}catch{}finally{Release(window);}}
                object desktop=null;try{object location=null,root=null;int hwnd;desktop=((dynamic)windows).FindWindowSW(ref location,ref root,8,out hwnd,1);ReadSelection(desktop,anchor,candidates,owners);}catch{}finally{Release(desktop);}
            }finally{Release(windows);Release(shell);}var choices=candidates.Select(x=>x.OrderBy(p=>p,StringComparer.OrdinalIgnoreCase).ToArray()).GroupBy(x=>String.Join("\n",x),StringComparer.OrdinalIgnoreCase).Select(x=>x.First()).ToArray();if(choices.Length!=1)throw new IOException("无法确定这一组已选文件。请在桌面或一个资源管理器文件夹中重新多选，再右键操作；不会猜测或只处理其中一个。");request.Paths=choices[0];long owner;if(owners.TryGetValue(String.Join("\n",choices[0]),out owner)&&owner!=0)request.Window=owner;return request;}
        static void ReadSelection(object window,string anchor,List<string[]> choices,Dictionary<string,long> owners){if(window==null)return;object document=null,items=null;try{document=((dynamic)window).Document;items=((dynamic)document).SelectedItems();var paths=new List<string>();int count=(int)((dynamic)items).Count;if(count<1||count>100)return;for(int i=0;i<count;i++){object item=null;try{item=((dynamic)items).Item(i);string path=(string)((dynamic)item).Path;if(String.IsNullOrEmpty(path)||!Path.IsPathRooted(path))return;paths.Add(Path.GetFullPath(path));}finally{Release(item);}}if(paths.Contains(anchor,StringComparer.OrdinalIgnoreCase)){choices.Add(paths.ToArray());try{owners[String.Join("\n",paths.OrderBy(p=>p,StringComparer.OrdinalIgnoreCase))]=Convert.ToInt64(((dynamic)window).HWND);}catch{}}}finally{Release(items);Release(document);}}
        static void Release(object value){if(value!=null&&Marshal.IsComObject(value))try{Marshal.FinalReleaseComObject(value);}catch{}}
    }
}
