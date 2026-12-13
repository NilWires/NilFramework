"""Read MSBuild evaluation JSON surrounded by diagnostic output."""
import json

def parse_msbuild_json(text):
    decoder=json.JSONDecoder()
    for offset,char in enumerate(text):
        if char!='{':continue
        try:value,_=decoder.raw_decode(text,offset)
        except ValueError:continue
        if isinstance(value,dict) and ('Properties' in value or 'Items' in value):return value
    raise ValueError('MSBuild did not return evaluation JSON; inspect the evaluation log')
