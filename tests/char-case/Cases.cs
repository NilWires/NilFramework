public static class CharChecks
{
 public static uint Digest(){
  uint hash=2166136261;
  for(int i=0;i<=65535;i++){
   char value=(char)i;
   hash=(hash^char.ToLowerInvariant(value))*16777619;
   hash=(hash^char.ToUpperInvariant(value))*16777619;
   hash=(hash^char.ToLower(value))*16777619;
   hash=(hash^char.ToUpper(value))*16777619;
  }
  return hash;
 }
}
