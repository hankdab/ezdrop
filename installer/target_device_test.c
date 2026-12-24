#include "target_device.h"
#include <stdio.h>
int main(void) {
    if (!target_device(0x0bda, 0xc820, 1, 2)) return 1;
    if (target_device(0x0bda, 0xc820, 1, 0)) return 2; /* Bluetooth */
    if (target_device(0x0bda, 0xc820, 1, 1)) return 3;
    if (target_device(0x0bda, 0xc820, 0, 2)) return 4; /* Parent/non-composite */
    if (target_device(0x2357, 0x012d, 0, 0)) return 5;
    if (target_device(0x0bda, 0xc832, 1, 2)) return 6;
    puts("Device selection passed: Wi-Fi only; Bluetooth, parent and other models rejected.");
    return 0;
}
