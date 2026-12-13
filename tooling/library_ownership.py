"""Inspect real library metadata without executing its code; enforce one type owner."""
import json
from pathlib import Path
from interop_models import run

def verify(dotnet,inspector,application,driver,dependency,output):
    output=Path(output);output.mkdir(parents=True,exist_ok=True);rows={};owners={}
    for role,path in [('application',application),('driver',driver),('deviceModel',dependency)]:
        data=json.loads(run([dotnet,inspector,'inspect',path],output/(role+'.json')))
        if data['referenceAssembly']:raise ValueError('Implementation required: '+role)
        types=set(data['types'])-{'<Module>'}
        for name in types:
            if name in owners:raise ValueError('Duplicate type owner: '+name)
            owners[name]=role
            if name.startswith('System.') and (role!='deviceModel' or not name.startswith('System.Device.Model.')):
                raise ValueError('Unexpected System.* definition in '+role+': '+name)
        rows[role]={'identity':data['identity'],'types':sorted(types),'references':data['references']}
    if not rows['deviceModel']['types'] or not all(name.startswith('System.Device.Model.') for name in rows['deviceModel']['types']):raise ValueError('Device.Model dependency closure mismatch')
    return {'result':'pass','singleTypeOwner':True,'systemCoreDefinitionsInConsumers':False,'assemblies':rows}
