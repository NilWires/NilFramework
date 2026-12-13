using System;using System.Device.I2c;using System.Device.Pwm;using System.Runtime.InteropServices;using Iot.Device.Rtc;using Iot.Device.ServoMotor;
namespace RtcServoTests;
public static class Cases {
 static void Check(bool x){if(!x)throw new InvalidOperationException("real driver assertion");}
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="rtc_model_reset")]static extern void Reset();
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="rtc_model_reg")]static extern int Reg(int n);
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="servo_model_pulse")]static extern int Pulse();
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="rtc_model_fault")]static extern void Fault(int mode);
 [DllImport("nilframework",CallingConvention=CallingConvention.Cdecl,EntryPoint="rtc_model_set_reg")]static extern void SetReg(int register,int value);
 public static int Dates(){Reset();using var rtc=new Ds3231(I2cDevice.Create(new I2cConnectionSettings(0,0x68)));var d=new DateTime(2024,2,29,23,59,58);rtc.DateTime=d;Check(Reg(0)==0x58&&Reg(1)==0x59&&Reg(2)==0x23&&Reg(4)==0x29&&Reg(5)==0x82&&Reg(6)==0x24);Check(rtc.DateTime==d);d=new DateTime(1999,12,31,1,2,3);rtc.DateTime=d;Check(Reg(5)==0x12&&Reg(6)==0x99&&rtc.DateTime==d);return 255;}
 public static int Alarms(){Reset();using var rtc=new Ds3231(I2cDevice.Create(new I2cConnectionSettings(0,0x68)));rtc.SetAlarmOne(new Ds3231AlarmOne(29,new TimeSpan(12,34,56),Ds3231AlarmOneMatchMode.DayOfMonthHoursMinutesSeconds));var a=rtc.ReadAlarmOne();Check(a.DayOfMonthOrWeek==29&&a.AlarmTime.Hours==12&&a.AlarmTime.Minutes==34&&a.AlarmTime.Seconds==56);return 255;}
 public static int Servo(){using var pwm=PwmChannel.CreateFromPin(2,50,0);using var servo=new ServoMotor(pwm);servo.Start();servo.WriteAngle(90);Check(Pulse()>=1497&&Pulse()<=1503);servo.WriteAngle(0);Check(Pulse()>=997&&Pulse()<=1003);servo.WriteAngle(180);Check(Pulse()>=1997&&Pulse()<=2003);bool bad=false;try{servo.WriteAngle(181);}catch(ArgumentOutOfRangeException){bad=true;}Check(bad);servo.Stop();return 255;}
 public static int Temperature(){Reset();using var rtc=new Ds3231(I2cDevice.Create(new I2cConnectionSettings(0,0x68)));Check(rtc.Temperature.DegreesCelsius==25.25);return 255;}
 // These assertions document pinned upstream defects, not correct sensor output.
 public static int UpstreamLimits(){Reset();using var rtc=new Ds3231(I2cDevice.Create(new I2cConnectionSettings(0,0x68)));SetReg(0x11,255);SetReg(0x12,192);Check(rtc.Temperature.DegreesCelsius==255.75);bool rejected=false;try{rtc.DateTime=new DateTime(2100,1,1);}catch(ArgumentException){rejected=true;}Check(rejected);return 255;}
 public static int BusErrors(){Reset();using var rtc=new Ds3231(I2cDevice.Create(new I2cConnectionSettings(0,0x68)));var before=new DateTime(2024,2,29,12,0,0);rtc.DateTime=before;Fault(1);rtc.DateTime=new DateTime(2025,1,1);Fault(0);Check(rtc.DateTime==before);Fault(2);bool invalid=false;try{var ignored=rtc.DateTime;}catch(ArgumentOutOfRangeException){invalid=true;}Fault(0);Check(invalid&&rtc.DateTime==before);return 255;}
}
