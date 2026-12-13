using System;
namespace System.Globalization;
// The compact formatters implement invariant culture only. This object exposes
// that policy; accepting a different culture would silently misformat values.
public class CultureInfo {
 private DateTimeFormatInfo? dateTimeFormat;
 public virtual DateTimeFormatInfo DateTimeFormat=>dateTimeFormat??(dateTimeFormat=new DateTimeFormatInfo(this));
 private NumberFormatInfo? numberFormat;
 public virtual NumberFormatInfo NumberFormat=>numberFormat??(numberFormat=new NumberFormatInfo(this));
 private static CultureInfo invariant;
 public CultureInfo(string name){if(name==null)throw new ArgumentNullException(nameof(name));if(name.Length!=0)throw new NotSupportedException("Only invariant culture is installed in this profile.");}
 public static CultureInfo InvariantCulture=>invariant??(invariant=new CultureInfo(""));
 public static CultureInfo CurrentCulture=>InvariantCulture;
 public static CultureInfo CurrentUICulture=>InvariantCulture;
 public virtual string Name=>"";public virtual CultureInfo Parent=>InvariantCulture;
 public override string ToString()=>Name;
 internal static void Select(CultureInfo value){if(value==null)throw new ArgumentNullException(nameof(value));if(value.Name!="")throw new NotSupportedException("Only invariant culture is installed in this profile.");}
}
