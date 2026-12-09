// Copyright (C) 2026 lethargicpillow and AltiumRLoader contributors.
// GPL-3.0-only; additional permission under GPLv3 section 7: see LICENSE-NOTICE.md.
using System;
using System.IO;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Globalization;
using System.Net;
using System.Net.Sockets;

namespace AltiumRLoader.Shared
{
    internal sealed class NetworkSettings
    {
        internal string Mode {get;}
        internal string Proxy {get;}
        internal static string FilePath=>Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),"AltiumRLoader","network.json");
        internal NetworkSettings(string mode,string proxy)
        {
            if(mode!="system"&&mode!="direct"&&mode!="manual")throw new InvalidDataException("Invalid network mode.");
            if(mode=="manual"){
                if(!ValidProxy(proxy))throw new InvalidDataException("Enter http://host:port or socks5://host:port, without credentials.");
            }else if(proxy!="")throw new InvalidDataException("Unexpected proxy address.");
            Mode=mode;Proxy=proxy;
        }
        internal static bool ValidProxy(string text)
        {
            if(string.IsNullOrEmpty(text)||text.Length>512)return false;
            var match=Regex.Match(text,@"\A(http|socks5)://([A-Za-z0-9.-]+|\[[0-9A-Fa-f:.]+\]):([0-9]{1,5})\z",RegexOptions.CultureInvariant);
            if(!match.Success||!ushort.TryParse(match.Groups[3].Value,NumberStyles.None,CultureInfo.InvariantCulture,out ushort port)||port==0)return false;
            string host=match.Groups[2].Value;
            if(host.StartsWith("[",StringComparison.Ordinal)&&(!IPAddress.TryParse(host.Substring(1,host.Length-2),out var ip)||ip.AddressFamily!=AddressFamily.InterNetworkV6))return false;
            return Uri.TryCreate(text,UriKind.Absolute,out var uri)&&!string.IsNullOrEmpty(uri.Host)&&string.IsNullOrEmpty(uri.UserInfo)&&
                string.IsNullOrEmpty(uri.Query)&&string.IsNullOrEmpty(uri.Fragment);
        }
        internal static NetworkSettings Load()
        {
            try{
                using var file=File.OpenRead(FilePath);
                if(file.Length>4096||file.Length<1)throw new InvalidDataException("Invalid network settings.");
                byte[] bytes=new byte[checked((int)file.Length)];file.ReadExactly(bytes);
                using var json=JsonDocument.Parse(bytes,new JsonDocumentOptions{MaxDepth=4});
                var root=json.RootElement;
                if(root.ValueKind!=JsonValueKind.Object)throw new InvalidDataException("Invalid network settings.");
                int count=0;string mode="",proxy="";
                bool hasMode=false,hasProxy=false;
                foreach(var field in root.EnumerateObject()){
                    count++;
                    if(field.Name=="mode"&&!hasMode){mode=field.Value.GetString()??throw new InvalidDataException("Invalid network mode.");hasMode=true;}
                    else if(field.Name=="proxy"&&!hasProxy){proxy=field.Value.GetString()??throw new InvalidDataException("Invalid proxy address.");hasProxy=true;}
                    else throw new InvalidDataException("Invalid network settings.");
                }
                if(count!=2||!hasMode||!hasProxy)throw new InvalidDataException("Invalid network settings.");
                return new NetworkSettings(mode,proxy);
            }catch(FileNotFoundException){return new NetworkSettings("system","");}
            catch(DirectoryNotFoundException){return new NetworkSettings("system","");}
        }
        internal void Save()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(FilePath)!);
            string temp=FilePath+"."+Guid.NewGuid().ToString("N")+".tmp";
            try{
                using(var stream=new FileStream(temp,FileMode.CreateNew,FileAccess.Write,FileShare.None)){
                    byte[] data=JsonSerializer.SerializeToUtf8Bytes(new{mode=Mode,proxy=Proxy});
                    stream.Write(data,0,data.Length);stream.Flush(true);
                }
                File.Move(temp,FilePath,true);
            }finally{if(File.Exists(temp))File.Delete(temp);}
        }
        internal string BrowserArguments()
        {
            switch(Mode){
                case "direct":return "--no-proxy-server";
                case "manual":return "--proxy-server="+Proxy;
                default:return "";
            }
        }
    }
}
