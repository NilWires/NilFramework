using System;using System.Runtime.InteropServices;
namespace nanoFramework.System.IO {
 public enum CardDetectState {Inserted=0,Removed=1}
 public class CardDetectChangedEventArgs:EventArgs {public CardDetectState CardState{get;}public uint SlotIndex{get;}internal CardDetectChangedEventArgs(CardDetectState state,uint slot){CardState=state;SlotIndex=slot;}}
}
namespace nanoFramework.System.IO.FileSystem {
 public delegate void CardDetectStateEventHandler(object sender,global::nanoFramework.System.IO.CardDetectChangedEventArgs e);
 public class SDCardSpiParameters {public uint slotIndex,spiBus,chipSelectPin;}
 public class SDCardMmcParameters {public uint slotIndex;public SDCard.SDDataWidth dataWidth;}
 public class CardDetectParameters {public bool enableCardDetectPin,cardDetectedState,autoMount;public uint cardDetectPin;}
 public class SDCard:IDisposable {
  public enum SDInterfaceType {System=0,Mmc=1,Spi=2}
  public enum SDDataWidth {_1_bit=1,_4_bit=2}
  private int token;private readonly uint slot,bus,pin,detectPin;private readonly SDInterfaceType kind;private readonly SDDataWidth width;private readonly bool detectState,autoMount;
  public SDCard(uint slotIndex=0){slot=slotIndex;kind=SDInterfaceType.System;autoMount=true;Initialize(null);}
  public SDCard(SDCardMmcParameters mmcParameters,CardDetectParameters cdParameters=null){if(mmcParameters==null)throw new ArgumentNullException(nameof(mmcParameters));slot=mmcParameters.slotIndex;width=mmcParameters.dataWidth;kind=SDInterfaceType.Mmc;if(width!=SDDataWidth._1_bit && width!=SDDataWidth._4_bit)throw new ArgumentOutOfRangeException(nameof(mmcParameters));detectPin=cdParameters==null?0:cdParameters.cardDetectPin;detectState=cdParameters!=null && cdParameters.cardDetectedState;autoMount=cdParameters==null || cdParameters.autoMount;Initialize(cdParameters);}
  public SDCard(SDCardSpiParameters spiParameters,CardDetectParameters cdParameters=null){if(spiParameters==null)throw new ArgumentNullException(nameof(spiParameters));slot=spiParameters.slotIndex;bus=spiParameters.spiBus;pin=spiParameters.chipSelectPin;kind=SDInterfaceType.Spi;if(bus<1 || bus>255 || pin>255)throw new ArgumentOutOfRangeException(nameof(spiParameters));detectPin=cdParameters==null?0:cdParameters.cardDetectPin;detectState=cdParameters!=null && cdParameters.cardDetectedState;autoMount=cdParameters==null || cdParameters.autoMount;Initialize(cdParameters);}
  private static int Check(int status){if(status==-6)throw new NotSupportedException("No SD-card BSP is installed for this route.");if(status<0)throw new global::System.IO.IOException("SD-card operation failed.");return status;}
  private void Initialize(CardDetectParameters cd){if(slot>2)throw new ArgumentOutOfRangeException("slotIndex");if(cd!=null && cd.enableCardDetectPin)throw new NotSupportedException("SD card-detect capability is not installed.");token=Check(Open((int)slot,(int)kind,kind==SDInterfaceType.Mmc?(width==SDDataWidth._1_bit?1:4):0,(int)bus,(int)pin));if(token==0)throw new InvalidOperationException("Invalid SD-card handle.");}
  private void Alive(){if(token==0)throw new ObjectDisposedException(nameof(SDCard));}
  public SDInterfaceType CardType=>kind;public uint SlotIndex=>slot;
  public bool IsMounted {get{Alive();return Check(State(token))==1;}}
  public bool CardDetectEnabled=>false;public bool IsCardDetected {get{Alive();return false;}}
  public SDCardMmcParameters MmcParameters=>new SDCardMmcParameters{slotIndex=slot,dataWidth=width};
  public SDCardSpiParameters SpiParameters=>new SDCardSpiParameters{slotIndex=slot,spiBus=bus,chipSelectPin=pin};
  public CardDetectParameters CdParameters=>new CardDetectParameters{enableCardDetectPin=false,cardDetectedState=detectState,cardDetectPin=detectPin,autoMount=autoMount};
  public event CardDetectStateEventHandler CardDetectChanged {add{Alive();if(value!=null)throw new NotSupportedException("SD card-detect capability is not installed.");}remove{Alive();}}
  public void Mount(){Alive();Check(MountNative(token));}
  public void Unmount(){Alive();Check(UnmountNative(token));}
  public void Dispose(){if(token==0)return;if(Check(State(token))==1)Check(UnmountNative(token));Check(Close(token));token=0;}
  [DllImport("nilframework",EntryPoint="hex_sdcard_open",CallingConvention=CallingConvention.Cdecl)]static extern int Open(int slot,int kind,int width,int bus,int pin);
  [DllImport("nilframework",EntryPoint="hex_sdcard_mount",CallingConvention=CallingConvention.Cdecl)]static extern int MountNative(int token);
  [DllImport("nilframework",EntryPoint="hex_sdcard_unmount",CallingConvention=CallingConvention.Cdecl)]static extern int UnmountNative(int token);
  [DllImport("nilframework",EntryPoint="hex_sdcard_state",CallingConvention=CallingConvention.Cdecl)]static extern int State(int token);
  [DllImport("nilframework",EntryPoint="hex_sdcard_close",CallingConvention=CallingConvention.Cdecl)]static extern int Close(int token);
 }
}
