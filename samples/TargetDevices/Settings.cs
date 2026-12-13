namespace NilFramework.Samples.DevicesDemo;
public static partial class Program {
    private const int LedPin=2,SpiBus=0,SpiClock=1000000,SpiBits=8,I2cBus=0,I2cAddress=48;
#if NILFRAMEWORK_STM32
    private const int SpiCs=4;
#elif NILFRAMEWORK_RP2354
    private const int SpiCs=17;
#else
    private const int SpiCs=7;
#endif
    private const System.Device.Spi.SpiMode SpiModeValue=System.Device.Spi.SpiMode.Mode0;
    private const System.Device.I2c.I2cBusSpeed I2cSpeed=System.Device.I2c.I2cBusSpeed.FastMode;
}
