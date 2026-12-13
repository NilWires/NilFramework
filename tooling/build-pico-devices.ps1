[CmdletBinding()]
param(
    [string]$PicoSdk=$env:PICO_SDK_PATH,
    [string]$ArmToolchain=$env:PICO_TOOLCHAIN_PATH,
    [string]$Ninja=(Get-Command ninja -ErrorAction SilentlyContinue).Source,
    [string]$Output="$(if($env:NILFRAMEWORK_WORK){$env:NILFRAMEWORK_WORK}else{Join-Path $env:LOCALAPPDATA 'NilFramework\work'})\builds\pico-devices-sdk"
)
$ErrorActionPreference='Stop'
$repo=Split-Path $PSScriptRoot -Parent
$lock=Get-Content "$PSScriptRoot/toolchain-lock.json" -Raw | ConvertFrom-Json
if (!$PicoSdk -or !(Test-Path "$PicoSdk/pico_sdk_init.cmake")) { throw 'Provide -PicoSdk' }
if (!$ArmToolchain -or !(Test-Path "$ArmToolchain/bin/arm-none-eabi-gcc.exe")) { throw 'Provide -ArmToolchain' }
if (!$Ninja -or !(Test-Path $Ninja)) { throw 'Provide -Ninja executable' }
$sdkCommit=& git -C $PicoSdk rev-parse HEAD
if ($LASTEXITCODE -ne 0 -or $sdkCommit -ne $lock.picoSdkCommit) { throw "Expected Pico SDK commit $($lock.picoSdkCommit)" }
$version=& "$ArmToolchain/bin/arm-none-eabi-gcc.exe" -dumpfullversion
if ($LASTEXITCODE -ne 0 -or $version -ne '14.2.1') { throw "Expected Arm GCC $($lock.armGcc)" }
$Output=[IO.Path]::GetFullPath($Output)
New-Item -ItemType Directory -Force -Path $Output | Out-Null
$savedSdk=$env:PICO_SDK_PATH; $savedToolchain=$env:PICO_TOOLCHAIN_PATH
try {
    $env:PICO_SDK_PATH=(Resolve-Path $PicoSdk).Path
    $env:PICO_TOOLCHAIN_PATH=(Resolve-Path $ArmToolchain).Path
    foreach ($pads in @(30,48)) {
        foreach ($configuration in @('Debug','Release')) {
            $build=Join-Path $Output "$pads-$configuration"
            $log=Join-Path $Output "$pads-$configuration.log"
            $package=if ($pads -eq 30) { 1 } else { 0 }
            & cmake -S "$repo/platforms/rp2354" -B $build -G Ninja "-DCMAKE_MAKE_PROGRAM=$Ninja" "-DCMAKE_BUILD_TYPE=$configuration" "-DPICO_RP2350A=$package" -DPICO_BOARD=nilframework_rp2354 -DNILFRAMEWORK_ADAPTERS_ONLY=ON -DNILFRAMEWORK_ADAPTER_LINK_TEST=ON -DPICO_NO_PICOTOOL=1 *> $log
            if ($LASTEXITCODE -ne 0) { throw "Configure failed: $log" }
            & cmake --build $build *>> $log
            if ($LASTEXITCODE -ne 0) { throw "Build failed: $log" }
            $elf=Join-Path $build 'nilframework_adapter_link_test.elf'
            $symbols=& "$ArmToolchain/bin/arm-none-eabi-nm.exe" --defined-only $elf
            if ($LASTEXITCODE -ne 0) { throw 'nm failed' }
            foreach ($name in @('hex_thread_sleep_ms','hex_system_init','hex_system_capabilities','hex_system_clock_get','hex_system_clock_set','hex_system_watchdog_start','hex_system_watchdog_feed','hex_system_watchdog_state','hex_system_reset_reason','hex_system_reboot','hex_rp2354_system_init','hex_settings_init','hex_settings_open','hex_settings_close','hex_settings_length','hex_settings_read','hex_settings_write','hex_settings_delete','hex_rp2354_settings_init','hex_fault_note','hex_fault_read','hex_fault_clear','hex_uart_init','hex_uart_deinit','hex_uart_recover','hex_uart_count','hex_uart_validate','hex_uart_open','hex_uart_configure','hex_uart_close','hex_uart_read','hex_uart_peek','hex_uart_consume','hex_uart_write','hex_uart_status','hex_uart_events','hex_uart_control','hex_uart_wait','hex_uart_rx','hex_analog_init','hex_analog_deinit','hex_analog_recover','hex_adc_info','hex_adc_open','hex_adc_read','hex_adc_close','hex_pwm_open','hex_pwm_frequency','hex_pwm_duty','hex_pwm_run','hex_pwm_close','hex_pwm_controller_info','hex_pwm_controller_prepare','hex_pwm_controller_open','ha_debug_exception','hex_gpio_irq_configure','hex_gpio_irq_poll','hex_gpio_irq_poll_timed','hex_gpio_irq_dropped','hex_clock_ticks','ha_delegate_invoke1','ha_delegate_invoke2','ha_delegate_combine','ha_delegate_remove','ha_delegate_equal','hex_delay_microseconds','ha_math_round','ha_uint64_string','ha_delegate_new','ha_delegate_invoke0','ha_numeric_abi_1','hex_rp2354_devices_init','hex_rp2354_devices_deinit','hex_devices_borrow_gpio_input','hex_devices_release_gpio_input','hex_gpio_count','hex_gpio_supported','hex_gpio_open','hex_gpio_close','hex_gpio_mode','hex_gpio_read','hex_gpio_write','hex_spi_open','hex_spi_close','hex_spi_transfer','hex_i2c_open','hex_i2c_close','hex_i2c_transfer','hex_rp2354_spi_start','hex_rp2354_i2c_start','hex_rp2354_async_poll','hex_rp2354_async_cancel','hex_rp2354_async_release','hex_rp2354_async_bind','hex_rp2354_async_unbind','hex_managed_spi_start','hex_managed_i2c_start','hex_managed_async_poll','hex_managed_async_cancel','hex_managed_async_release')) {
                if (!($symbols -match "\b$name`$")) { throw "Missing linked API: $name" }
            }
            Write-Output "PASS Pico SDK $($lock.picoSdk), Cortex-M33, $pads GPIO, $configuration, GPIO/ADC/PWM/UART/SPI/I2C and runtime linked APIs"
            & "$ArmToolchain/bin/arm-none-eabi-size.exe" $elf
            if ($LASTEXITCODE -ne 0) { throw 'size failed' }
        }
    }
} finally {
    $env:PICO_SDK_PATH=$savedSdk; $env:PICO_TOOLCHAIN_PATH=$savedToolchain
}
