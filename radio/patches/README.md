The RTL8821C patch targets OpenIPC/devourer commit
`74c6b37ce1c7ae198873d3a720466def691b86fb`. After fetching verified sources,
run `scripts/Apply-RadioPatches.ps1` before building the radio targets.
The script checks the exact input/output SHA-256 and is safe to rerun.

This applies the primary-subchannel mapping and MAC response bandwidth setup
to the separate 8821C path. The bundled upstream 8822B patch does not reach it.
At channel 149/80 MHz the center remains 155, while SC20 becomes 4 and
REG_DATA_SC becomes 0xa4. Register readback must match before startup succeeds.

References:
- https://github.com/torvalds/linux/blob/master/drivers/net/wireless/realtek/rtw88/mac.c (`rtw_set_channel_mac`)
- https://github.com/torvalds/linux/blob/master/drivers/net/wireless/realtek/rtw88/rtw8821c.c
- `src/patches/devourer-02-jaguar2-80mhz-primary-and-mac-bw.patch`

Bidirectional transfers were verified on Windows with an independent BLE controller.
This does not establish USB-combo Bluetooth compatibility.

`rtl8821c-5ghz-bt-coexistence.patch` is an experimental, unapplied comparison.
It follows the Realtek 8821C PHASE_5G grant policy (BT PTA, WLAN high) and
coex table 0. Register readback passed during bring-up, but neither BLE v3 nor
v1 produced an iPhone receiver endpoint. The working channel-only HAL and
bridge were restored; this patch is not part of the normal build.
Reference: morrownr/8821cu-20210916 at
`bda65aac150d2cde0df9603206eec23a6f3b77c4`,
`hal/btc/halbtc8821c1ant.c` (set_ant_path, set_gnt_bt, table).
