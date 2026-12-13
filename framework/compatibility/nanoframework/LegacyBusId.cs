using System;
namespace NilFramework.Compatibility;
internal static class LegacyBusId {
 internal static int Parse(string text,string prefix){if(text==null)throw new ArgumentNullException(nameof(text));if(text.Length<=prefix.Length || text.Length>prefix.Length+3)throw new ArgumentException("Expected a numbered bus selector.",nameof(text));for(int i=0;i<prefix.Length;i++)if(text[i]!=prefix[i])throw new ArgumentException("Invalid bus selector.",nameof(text));int value=0;for(int i=prefix.Length;i<text.Length;i++){char c=text[i];if(c<'0' || c>'9')throw new ArgumentException("Invalid bus selector.",nameof(text));value=value*10+c-'0';}if(value<1 || value>255)throw new ArgumentOutOfRangeException(nameof(text));return value;}
}
