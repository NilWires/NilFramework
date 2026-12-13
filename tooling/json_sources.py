"""Explicit closed-schema port of nanoFramework.Json; parser/converters retained."""
import hashlib
from pathlib import Path

def prepare(sources,output,repo):
 output=Path(output);output.mkdir(parents=True,exist_ok=True);result=[];changes=[]
 for source in map(Path,sources):
  original=source.read_bytes();text=original.decode('utf-8-sig').replace('\r\n','\n');reasons=[]
  if source.name=='JsonSerializer.cs':
   start=text.index('        private static string SerializeClass(');end=text.index('        /// <summary>\n        /// Convert an IEnumerable',start)
   text=text[:start]+'''        private static string SerializeClass(object o, Type type)
        {
            Hashtable members = new();
            foreach (var member in global::NilFramework.Json.JsonContracts.Properties(type))
                members.Add(member.Name, global::NilFramework.Json.JsonContracts.ReadProperty(member, o));
            return SerializeIDictionary(members);
        }

'''+text[end:];reasons.append('replace member reflection with explicitly registered property getters; retain actual JSON serialization')
  if source.name=='JsonConvert.cs':
   needle='ConstructorInfo ci = rootType.GetConstructor(types);'
   if text.count(needle)!=1 or text.count('ch.ToLower()')!=2 or text.count('Array.CreateInstance(')!=2:raise ValueError('Unexpected JSON constructor/char/array lowering shape')
   text=text.replace(needle,'var ci = global::NilFramework.Json.JsonContracts.Constructor(rootType);').replace('ch.ToLower()','char.ToLower(ch)').replace('Array.CreateInstance(','global::NilFramework.Json.JsonContracts.CreateArray(');reasons.extend(['replace constructor reflection with registered factory','lower nanoFramework char instance ToLower to equivalent static call','limit dynamic arrays to explicitly registered array factories'])
  if source.name=='TypeUtils.cs':
   needle='ValueTypeType == type?.BaseType'
   if text.count(needle)!=1:raise ValueError('Unexpected JSON value-type test')
   text=text.replace(needle,'type != null && type.IsValueType && !type.IsEnum');reasons.append('express direct ValueType base test through bounded value/enum flags')
  if source.name=='MemberResolver.cs':
   replacements={'objectType.GetField(memberName)':'global::NilFramework.Json.JsonContracts.GetField(objectType, memberName)',
    'objectType.GetMethod("get_" + memberName)':'global::NilFramework.Json.JsonContracts.GetGetter(objectType, memberName, false)',
    'objectType.GetMethod("set_" + memberName)':'global::NilFramework.Json.JsonContracts.GetSetter(objectType, memberName, false)',
    'private static FieldInfo GetFieldInfoCaseInsensitive':'private static global::NilFramework.Json.JsonMember GetFieldInfoCaseInsensitive',
    'objectType.GetFields()':'global::NilFramework.Json.JsonContracts.GetFields(objectType)'}
   for old,new in replacements.items():
    if text.count(old)!=1:raise ValueError('Unexpected JSON member resolver shape: '+old)
    text=text.replace(old,new)
   start=text.index('        private static MethodInfo GetMethodCaseInsensitive(');end=text.index('        private MemberSet HandleNullPropertyMember',start)
   text=text[:start]+'''        private static global::NilFramework.Json.JsonMethod GetMethodCaseInsensitive(Type objectType, string methodName)
        {
            return global::NilFramework.Json.JsonContracts.GetMethod(objectType, methodName, true);
        }

'''+text[end:];reasons.append('resolve fields and property accessors only through explicit closed schemas')
  if reasons:
   target=output/source.name;target.write_text(text,encoding='utf-8');changes.append({'original':str(source),'compiled':str(target),'originalSha256':hashlib.sha256(original).hexdigest(),'compiledSha256':hashlib.sha256(target.read_bytes()).hexdigest(),'changes':reasons});result.append(str(target))
  else:result.append(str(source))
 result.append(str(Path(repo)/'framework/interop/JsonContracts.cs'))
 return result,changes
