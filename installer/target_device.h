/* Only the Wi-Fi child of this RTL8821CU composite device is eligible. */
#ifndef RTL8821CU_TARGET_DEVICE_H
#define RTL8821CU_TARGET_DEVICE_H
static int target_device(unsigned vid, unsigned pid, int composite, unsigned interface_number) {
    return vid == 0x0bda && pid == 0xc820 && composite && interface_number == 2;
}
#endif
