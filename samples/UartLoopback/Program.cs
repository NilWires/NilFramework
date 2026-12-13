using System.IO.Ports;
namespace NilFramework.Samples.UartLoopback;
public static class Program {
    // Native startup configures COM1; a model or an intentional TX/RX loopback is required.
    public static int Run() {
        using var port=new SerialPort("COM1",115200);
        port.ReadTimeout=100;port.WriteTimeout=100;
        port.Open();port.WriteLine("NilFramework UART");
        return port.ReadLine()=="NilFramework UART" ? 255 : 0;
    }
}
