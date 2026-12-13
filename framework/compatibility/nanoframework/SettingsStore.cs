using System;using System.IO;using System.Text;using System.Runtime.InteropServices;
namespace NilFramework.Storage;
// Explicit opt-in key/value storage. This does not impersonate nanoFramework File APIs.
public sealed class SettingsStore:IDisposable {
 private int handle;
 public SettingsStore(){int t=Open();Check(t);handle=t;}
 private void Ready(){if(handle==0)throw new InvalidOperationException("Settings store is closed.");}
 private static void Check(int e){if(e==-6)throw new NotSupportedException("No persistent settings provider configured.");if(e==-9)throw new InvalidOperationException("Settings capacity exceeded.");if(e<0)throw new IOException("Settings operation failed; reopen/read to determine a possibly committed write.");}
 private static byte[] Key(string key){if(key==null)throw new ArgumentNullException("key");byte[] bytes=Encoding.UTF8.GetBytes(key);if(bytes.Length<1||bytes.Length>31)throw new ArgumentOutOfRangeException("key");return bytes;}
 public bool TryGetValue(string key,out byte[] value){Ready();byte[] k=Key(key);int n=Length(handle,k,k.Length);if(n==-13){value=new byte[0];return false;}Check(n);var b=new byte[n];int count=Read(handle,k,k.Length,b,b.Length);Check(count);if(count!=n)throw new IOException("Settings changed while reading.");value=b;return true;}
 public void SetValue(string key,byte[] value){Ready();if(value==null)throw new ArgumentNullException("value");if(value.Length>256)throw new ArgumentOutOfRangeException("value");byte[] k=Key(key);Check(Write(handle,k,k.Length,value,value.Length));}
 public bool Remove(string key){Ready();byte[] k=Key(key);int e=Delete(handle,k,k.Length);Check(e);return e!=0;}
 public void Dispose(){if(handle==0)return;Check(Close(handle));handle=0;}
 [DllImport("nilframework",EntryPoint="hex_settings_open",CallingConvention=CallingConvention.Cdecl)]static extern int Open();
 [DllImport("nilframework",EntryPoint="hex_settings_close",CallingConvention=CallingConvention.Cdecl)]static extern int Close(int token);
 [DllImport("nilframework",EntryPoint="hex_settings_length",CallingConvention=CallingConvention.Cdecl)]static extern int Length(int token,byte[] key,int count);
 [DllImport("nilframework",EntryPoint="hex_settings_read",CallingConvention=CallingConvention.Cdecl)]static extern int Read(int token,byte[] key,int count,byte[] value,int capacity);
 [DllImport("nilframework",EntryPoint="hex_settings_write",CallingConvention=CallingConvention.Cdecl)]static extern int Write(int token,byte[] key,int count,byte[] value,int length);
 [DllImport("nilframework",EntryPoint="hex_settings_delete",CallingConvention=CallingConvention.Cdecl)]static extern int Delete(int token,byte[] key,int count);
}
