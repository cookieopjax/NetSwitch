using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Web.Script.Serialization;
using System.Windows.Forms;

namespace NetSwitch {
    public sealed class ReleaseInfo {
        public Version Version;
        public string Tag, AssetName, Sha256;
        public Uri DownloadUrl;
        public long Size;
    }
    public static class Updater {
        public const string Repo = "cookieopjax/NetSwitch";
        const string LatestEndpoint = "https://api.github.com/repos/" + Repo + "/releases/latest";
        const int MaxAsset = 8 * 1024 * 1024;
        static string InstallRoot { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "NetSwitch"); } }
        static string StageRoot { get { return Path.Combine(InstallRoot, ".update"); } }
        public static Version Current { get { return Normalize(typeof(Updater).Assembly.GetName().Version); } }

        public static Version Normalize(Version v) { return new Version(v.Major,v.Minor,Math.Max(0,v.Build),Math.Max(0,v.Revision)); }
        static string GetText(Dictionary<string,object> obj, string key) { object v; return obj.TryGetValue(key,out v) ? v as string : null; }
        static bool IsTrue(Dictionary<string,object> obj,string key) { object v; return obj.TryGetValue(key,out v) && v is bool && (bool)v; }
        public static bool ValidDigest(string digest) { return digest != null && digest.Length==64 && digest.All(c=>Uri.IsHexDigit(c)); }
        public static ReleaseInfo ParseLatest(string json, Version current) {
            var root = new JavaScriptSerializer().DeserializeObject(json) as Dictionary<string,object>;
            if (root==null) throw new InvalidDataException("無法讀取版本資訊。");
            string tag=GetText(root,"tag_name"); Version v;
            if (IsTrue(root,"draft") || IsTrue(root,"prerelease") || String.IsNullOrEmpty(tag) ||
                !tag.StartsWith("v",StringComparison.Ordinal) || !Version.TryParse(tag.Substring(1),out v) ||
                v.Build<0 || v.Revision>=0 || tag!="v"+v.ToString(3)) return null;
            v=Normalize(v);
            if (v<=Normalize(current)) return null;
            object value;
            var assets=root.TryGetValue("assets",out value) ? value as object[] : null;
            if (assets==null) throw new InvalidDataException("新版沒有可用的 Windows 執行檔。");
            string fullName="NetSwitch-"+v.ToString(3)+".exe";
            string shortName=v.Build==0 ? "NetSwitch-"+v.ToString(2)+".exe" : fullName;
            foreach (var item in assets) {
                var a=item as Dictionary<string,object>; if(a==null) continue;
                string name=GetText(a,"name");
                if(name!=shortName && name!=fullName) continue;
                string digest=GetText(a,"digest");
                string url=GetText(a,"browser_download_url");
                string expected="https://github.com/"+Repo+"/releases/download/"+tag+"/"+name;
                long size;
                if (url!=expected || GetText(a,"state")!="uploaded" || digest==null || !digest.StartsWith("sha256:",StringComparison.Ordinal) ||
                    !ValidDigest(digest.Substring(7)) || !a.TryGetValue("size",out value) ||
                    !Int64.TryParse(Convert.ToString(value,System.Globalization.CultureInfo.InvariantCulture),out size) || size<=0 || size>MaxAsset)
                    throw new InvalidDataException("新版下載資訊不符合安全驗證條件。");
                return new ReleaseInfo { Version=v,Tag=tag,AssetName=name,Sha256=digest.Substring(7).ToLowerInvariant(),DownloadUrl=new Uri(url),Size=size };
            }
            throw new InvalidDataException("新版尚未提供相容的執行檔。");
        }
        static bool ApprovedHost(Uri u, bool api) {
            if (u==null || u.Scheme!="https" || !u.IsDefaultPort || !String.IsNullOrEmpty(u.UserInfo)) return false;
            return api ? u.Host=="api.github.com" : u.Host=="github.com" || u.Host=="release-assets.githubusercontent.com" || u.Host=="objects.githubusercontent.com";
        }
        static HttpWebResponse Open(Uri uri, bool api) {
            // .NET Framework 4.x build: require TLS 1.2 with normal OS certificate validation.
            ServicePointManager.SecurityProtocol = (SecurityProtocolType)3072;
            for (int redirects=0;redirects<=5;redirects++) {
                if(!ApprovedHost(uri,api)) throw new InvalidDataException("更新網址不受信任。");
                var req=(HttpWebRequest)WebRequest.Create(uri);
                req.UserAgent="NetSwitch/"+Current.ToString(3);
                req.Accept=api?"application/vnd.github+json":"application/octet-stream";
                req.AllowAutoRedirect=false;
                req.Timeout=12000; req.ReadWriteTimeout=12000;
                HttpWebResponse response=(HttpWebResponse)req.GetResponse();
                int code=(int)response.StatusCode;
                if(code>=300 && code<400) {
                    string location=response.Headers["Location"]; response.Dispose();
                    if(String.IsNullOrEmpty(location)) throw new InvalidDataException("更新網址重新導向失敗。");
                    uri=new Uri(uri,location); continue;
                }
                if(code!=200) { response.Dispose(); throw new InvalidDataException("下載伺服器回應異常。"); }
                return response;
            }
            throw new InvalidDataException("更新網址重新導向次數過多。");
        }
        static long CopyLimited(Stream input, Stream output, long limit) {
            var buffer=new byte[16384]; int n; long total=0;
            while((n=input.Read(buffer,0,buffer.Length))>0) {
                total+=n; if(total>limit) throw new InvalidDataException("下載檔案超過預期大小。");
                output.Write(buffer,0,n);
            }
            return total;
        }
        public static ReleaseInfo Check() {
            using(var response=Open(new Uri(LatestEndpoint),true))
            using(var stream=response.GetResponseStream())
            using(var ms=new MemoryStream()) {
                CopyLimited(stream,ms,1024*1024);
                return ParseLatest(Encoding.UTF8.GetString(ms.ToArray()),Current);
            }
        }
        public static string HashFile(string path) {
            using(var stream=File.OpenRead(path)) using(var sha=SHA256.Create())
                return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-","").ToLowerInvariant();
        }
        public static void VerifyFile(string path,string digest,long size,Version expected) {
            if(!ValidDigest(digest) || new FileInfo(path).Length!=size || !String.Equals(HashFile(path),digest,StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("更新檔案 SHA-256 或大小驗證失敗。");
            var info=FileVersionInfo.GetVersionInfo(path); Version v;
            if(info.ProductName!="NetSwitch" || !Version.TryParse(info.FileVersion,out v) || Normalize(v)!=Normalize(expected))
                throw new InvalidDataException("更新檔案版本或產品名稱不符。");
        }
        static void SafeDirectory(string path) {
            if(Directory.Exists(path) && (File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0)
                throw new IOException("更新目錄不可以是重新解析點。");
            Directory.CreateDirectory(path);
            if((File.GetAttributes(path)&FileAttributes.ReparsePoint)!=0) throw new IOException("更新目錄不安全。");
        }
        public static string Download(ReleaseInfo release) {
            if(release==null || release.Version<=Current || !ValidDigest(release.Sha256)) throw new InvalidDataException("更新版本無效。");
            SafeDirectory(InstallRoot); SafeDirectory(StageRoot);
            string folder=Path.Combine(StageRoot,Guid.NewGuid().ToString("N")); SafeDirectory(folder);
            string path=Path.Combine(folder,"NetSwitch-update.exe");
            try {
                using(var response=Open(release.DownloadUrl,false))
                using(var input=response.GetResponseStream())
                using(var output=new FileStream(path,FileMode.CreateNew,FileAccess.Write,FileShare.None)) {
                    if(CopyLimited(input,output,release.Size)!=release.Size) throw new InvalidDataException("更新檔案下載不完整。");
                }
                VerifyFile(path,release.Sha256,release.Size,release.Version);
                return path;
            } catch { try { if(File.Exists(path))File.Delete(path); Directory.Delete(folder,false); } catch { } throw; }
        }
        public static void StartInstaller(string path,string digest) {
            if(!ValidDigest(digest)) throw new InvalidDataException("更新雜湊值無效。");
            string token=Guid.NewGuid().ToString("N");
            using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,"Local\\NetSwitchUpdate-"+token))
            using(var installer=Process.Start(new ProcessStartInfo(path,"--apply-update "+Process.GetCurrentProcess().Id+" "+digest+" "+token) {
                UseShellExecute=false,WorkingDirectory=InstallRoot
            })) {
                if(installer==null || !ready.WaitOne(10000)) throw new IOException("更新程式未完成啟動驗證，原本的程式會繼續執行。");
            }
        }
        public static void ReplaceFile(string candidate,string destination,string backup) {
            if(File.Exists(destination)) File.Replace(candidate,destination,backup);
            else File.Move(candidate,destination);
        }
        public static void Apply(string[] args) {
            string target=Path.Combine(InstallRoot,"NetSwitch.exe");
            string self=Path.GetFullPath(Application.ExecutablePath);
            string folder=Path.GetDirectoryName(self);
            Guid stageId, token; int parent; bool parentExited=false, replaced=false;
            string previous=Path.Combine(folder,"previous.exe");
            try {
                if(args.Length!=4 || !Int32.TryParse(args[1],out parent) || parent<=0 || parent==Process.GetCurrentProcess().Id ||
                    !ValidDigest(args[2]) || !String.Equals(Path.GetDirectoryName(folder),StageRoot,StringComparison.OrdinalIgnoreCase) ||
                    !Guid.TryParseExact(args[3],"N",out token) || !Guid.TryParseExact(Path.GetFileName(folder),"N",out stageId) || Path.GetFileName(self)!="NetSwitch-update.exe")
                    throw new InvalidDataException("更新啟動參數無效。");
                SafeDirectory(InstallRoot); SafeDirectory(StageRoot); SafeDirectory(folder);
                VerifyFile(self,args[2],new FileInfo(self).Length,Current);
                using(var ready=EventWaitHandle.OpenExisting("Local\\NetSwitchUpdate-"+args[3])) ready.Set();
                try {
                    using(var old=Process.GetProcessById(parent)) {
                        if(!old.WaitForExit(30000)) throw new IOException("原本的 NetSwitch 尚未結束，未更動程式。");
                    }
                } catch(ArgumentException) { }
                parentExited=true;
                if(File.Exists(target)) {
                    if((File.GetAttributes(target)&FileAttributes.ReparsePoint)!=0) throw new IOException("安裝檔案不安全。");
                    Version installed;
                    if(Version.TryParse(FileVersionInfo.GetVersionInfo(target).FileVersion,out installed) && Normalize(installed)>Current)
                        throw new IOException("已安裝更新的版本，不會降級。");
                }
                string copy=Path.Combine(folder,"replacement.exe");
                File.Copy(self,copy,false);
                VerifyFile(copy,args[2],new FileInfo(self).Length,Current);
                ReplaceFile(copy,target,previous); replaced=true;
                string readyToken=Guid.NewGuid().ToString("N");
                using(var ready=new EventWaitHandle(false,EventResetMode.ManualReset,"Local\\NetSwitchInstalled-"+readyToken))
                using(var updated=Process.Start(new ProcessStartInfo(target,"--background --update-ready "+readyToken) { UseShellExecute=false, WorkingDirectory=InstallRoot })) {
                    if(updated==null) throw new IOException("新版程式無法啟動。");
                    if(!ready.WaitOne(15000)) {
                        if(updated.HasExited) throw new IOException("新版程式啟動失敗，正在嘗試還原上一個版本。");
                        MessageBox.Show("新版已啟動，但尚未收到啟動確認。原始版本備份已保留。","NetSwitch",MessageBoxButtons.OK,MessageBoxIcon.Warning);
                    }
                }
            } catch(Exception e) {
                // The replacement is atomic. If starting the replacement failed, restore
                // the previous installed file where possible, then restart it.
                if(replaced && File.Exists(previous)) {
                    try { File.Replace(previous,target,null); replaced=false; } catch { }
                }
                if(parentExited && !replaced && File.Exists(target)) {
                    try { Process.Start(new ProcessStartInfo(target,"--background"){UseShellExecute=false,WorkingDirectory=InstallRoot}); } catch { }
                }
                MessageBox.Show(e.Message,"NetSwitch 更新失敗",MessageBoxButtons.OK,MessageBoxIcon.Warning);
            }
        }
    }
}
