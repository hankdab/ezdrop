/* Adapted from PulseIt's libwdi frontend. SPDX-License-Identifier: GPL-3.0-or-later */
#include <stdio.h>
#include <string.h>
#include "libwdi.h"
#include "target_device.h"

int main(int argc, char** argv) {
    struct wdi_device_info *list = NULL, *target = NULL;
    struct wdi_options_create_list scan = {0};
    struct wdi_options_prepare_driver prepare = {0};
    struct wdi_options_install_driver install = {0};
    int matches = 0, result;
    const int inspect = argc == 2 && !strcmp(argv[1], "--inspect");
    const int prepare_only = argc == 3 && !strcmp(argv[1], "--prepare");
    const int do_install = argc == 3 && !strcmp(argv[1], "--install");
    if (!inspect && !prepare_only && !do_install) {
        puts("rtl8821cu-usb --inspect | --prepare DIR | --install DIR (only 0bda:c820 MI_02)");
        return 2;
    }
    scan.list_all = TRUE;
    result = wdi_create_list(&list, &scan);
    if (result) { fprintf(stderr, "Enumeration: %s\n", wdi_strerror(result)); return 1; }
    for (struct wdi_device_info* device = list; device; device = device->next) {
        if (target_device(device->vid, device->pid, device->is_composite, device->mi)) {
            ++matches;
            target = device;
        }
    }
    if (matches != 1) {
        fprintf(stderr, "Need exactly one RTL8821CU Wi-Fi MI_02; found %d. No changes.\n", matches);
        wdi_destroy_list(list);
        return 1;
    }
    if (!target->hardware_id || !strstr(target->hardware_id, "&MI_02")) {
        fputs("Unexpected hardware ID. No changes.\n", stderr);
        wdi_destroy_list(list);
        return 1;
    }
    printf("Target: %s, current service: %s\n", target->hardware_id,
           target->driver ? target->driver : "none");
    if (inspect) { wdi_destroy_list(list); return 0; }
    if (do_install && target->driver && !_stricmp(target->driver, "WinUSB")) {
        puts("Already using WinUSB. No changes.");
        wdi_destroy_list(list);
        return 0;
    }
    prepare.driver_type = WDI_WINUSB;
    prepare.vendor_name = "Realtek";
    if (prepare_only) {
        prepare.disable_cat = TRUE;
        prepare.disable_signing = TRUE;
    }
    result = wdi_prepare_driver(target, argv[2], "rtl8821cu-awdl.inf", &prepare);
    if (!result && do_install) {
        install.pending_install_timeout = 120000;
        result = wdi_install_driver(target, argv[2], "rtl8821cu-awdl.inf", &install);
    }
    printf("%s: %s\n", prepare_only ? "Prepare" : "Install", wdi_strerror(result));
    wdi_destroy_list(list);
    return result ? 1 : 0;
}
