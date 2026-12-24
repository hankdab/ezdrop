extern "C" {
#include "awdl_netif.h"
}
#include <cstring>
#include "gtest/gtest.h"

TEST(netif, rfc4291_link_local_matches_eui64) {
	/* RFC 4291 appendix A style: flip the U/L bit, insert ff:fe. */
	struct ether_addr mac = {{0x00, 0x1b, 0x63, 0x84, 0x45, 0xe6}};
	uint8_t want[16] = {0xfe, 0x80, 0, 0, 0, 0, 0, 0, 0x02, 0x1b, 0x63, 0xff, 0xfe, 0x84, 0x45, 0xe6};
	uint8_t got[16];
	awdl_rfc4291_addr(&mac, got);
	EXPECT_EQ(memcmp(got, want, 16), 0);

	struct ether_addr local = {{0x02, 0, 0, 0, 0, 0x0a}}; /* locally administered, as AWDL uses */
	awdl_rfc4291_addr(&local, got);
	EXPECT_EQ(got[8], 0x00);
	EXPECT_EQ(got[15], 0x0a);
}
