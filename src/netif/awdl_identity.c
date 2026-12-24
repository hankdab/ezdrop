#include "awdl_netif.h"
#include <string.h>

/* OS-independent RFC 4291 modified EUI-64. Shared by all native backends. */
void awdl_rfc4291_addr(const struct ether_addr *mac, uint8_t out[16]) {
    const uint8_t *m = mac->ether_addr_octet;
    memset(out, 0, 16);
    out[0] = 0xfe; out[1] = 0x80;
    out[8] = m[0] ^ 0x02;
    out[9] = m[1]; out[10] = m[2];
    out[11] = 0xff; out[12] = 0xfe;
    out[13] = m[3]; out[14] = m[4]; out[15] = m[5];
}
