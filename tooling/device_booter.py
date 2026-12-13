"""Flash layout of a board that carries the NilFramework bootloader.

The build links an application behind the bootloader with this layout. The bootloader
itself is built, installed and talked to by the C# device tool
(tooling/NilFramework.Device/Booter.cs and BooterBuild.cs), which holds the same numbers.
"""
FLASH_BASE=0x08000000
BOOTER_BYTES=16*1024   # Reserved at the start of Flash: code, then one record page.
# Chips the bootloader exists for: product ID its chip loader reports, and the Flash page size.
CHIPS={0x479:{'names':['G491','G4A1'],'pageBytes':2048}}

class BooterError(RuntimeError):pass

def supported(profile):
    return profile.get('platform')=='STM32' and profile['hardware'].get('family')=='G4' and any(profile['hardware']['chip'].upper().startswith(name) for row in CHIPS.values() for name in row['names'])

def layout(profile):
    """Flash layout of a board that carries the bootloader."""
    if not supported(profile):raise BooterError('The NilFramework bootloader is not available for '+profile['hardware']['chip'])
    hardware=profile['hardware'];chip=next(product for product,row in CHIPS.items() if any(hardware['chip'].upper().startswith(name) for name in row['names']));page=CHIPS[chip]['pageBytes']
    return {'chip':chip,'pageBytes':page,'booterBytes':BOOTER_BYTES,'record':FLASH_BASE+BOOTER_BYTES-page,'appBase':FLASH_BASE+BOOTER_BYTES,'flashEnd':FLASH_BASE+hardware['flashBytes'],'ramBase':hardware['ramBase'],'ramBytes':hardware['ramBytes']}
