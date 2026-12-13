"""Which connection the cooperative debug agent of an STM32 Debug build uses."""
# Boards whose agent runs on the chip's own USB port. USB needs an exact 48 MHz.
# F4 takes it from the crystal, so the crystal frequency is part of the entry; a
# wrong value shows at once, because the board does not enumerate (12 MHz was
# confirmed that way on the board). H7 has an internal 48 MHz oscillator that is
# trimmed against the USB bus itself and needs no board data.
USB_BOARDS={'sparkfun-thing-plus-stm32':{'crystalHz':12000000},'stm32h743-dev':{}}

def transport(board,hardware):
    """'uart' (console UART), 'usb' (the chip's USB port as a serial port) or None."""
    family=(hardware or {}).get('family')
    if family=='G4':return 'uart'
    if family in ('F4','H7') and board in USB_BOARDS:return 'usb'
    return None

def build_defines(board):
    """Compiler defines the USB transport needs for this board."""
    crystal=USB_BOARDS[board].get('crystalHz')
    return ['HEX_AGENT_USB_HSE_HZ='+str(crystal)] if crystal else []
