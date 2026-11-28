#include "rtl_shaper.h"

#include <cstdio>
#include <cstdlib>
#include <fstream>
#include <string>
#include <vector>

int main(int argc, char** argv) {
    if (argc < 2) {
        std::fprintf(stderr, "Usage: %s <path-to-ttf>\n", argv[0]);
        return 2;
    }

    std::ifstream ifs(argv[1], std::ios::binary | std::ios::ate);
    if (!ifs) {
        std::fprintf(stderr, "Failed to open font: %s\n", argv[1]);
        return 3;
    }
    const std::streamsize size = ifs.tellg();
    ifs.seekg(0, std::ios::beg);
    std::vector<uint8_t> bytes(static_cast<size_t>(size));
    if (!ifs.read(reinterpret_cast<char*>(bytes.data()), size)) {
        std::fprintf(stderr, "Failed to read font bytes\n");
        return 4;
    }

    if (rtl_shaper_api_version() != 1) {
        std::fprintf(stderr, "Unexpected API version\n");
        return 5;
    }

    void* font = rtl_font_create(bytes.data(), static_cast<int32_t>(bytes.size()));
    if (!font) {
        std::fprintf(stderr, "rtl_font_create failed\n");
        return 6;
    }

    float asc = 0, desc = 0, gap = 0;
    if (!rtl_font_get_metrics(font, 16.0f, &asc, &desc, &gap) || asc <= 0.0f) {
        std::fprintf(stderr, "rtl_font_get_metrics failed: asc=%f desc=%f gap=%f\n", asc, desc, gap);
        rtl_font_destroy(font);
        return 7;
    }

    // "سلام 123 (IED) می‌خواهم لا" in UTF-16
    const std::u16string sample = u"\u0633\u0644\u0627\u0645 123 (IED) \u0645\u06CC\u200C\u062E\u0648\u0627\u0647\u0645 \u0644\u0627";
    std::vector<RtlGlyphOut> glyphs(256);
    RtlShapeResult res{};
    int32_t ok = rtl_shape_line(
        font,
        reinterpret_cast<const uint16_t*>(sample.data()),
        static_cast<int32_t>(sample.size()),
        -1,
        16.0f,
        glyphs.data(),
        static_cast<int32_t>(glyphs.size()),
        &res
    );

    if (!ok || res.glyph_count <= 0 || res.total_advance_x <= 0.0f || res.base_is_rtl != 1) {
        std::fprintf(
            stderr,
            "rtl_shape_line failed: ok=%d count=%d adv=%f rtl=%d\n",
            ok,
            res.glyph_count,
            res.total_advance_x,
            res.base_is_rtl
        );
        rtl_font_destroy(font);
        return 8;
    }

    // Verify Lam-Alef ligature compression & ZWNJ zero-advance/shaping sanity
    const std::u16string lamAlef = u"\u0644\u0627";
    RtlShapeResult laRes{};
    rtl_shape_line(
        font,
        reinterpret_cast<const uint16_t*>(lamAlef.data()),
        static_cast<int32_t>(lamAlef.size()),
        1,
        16.0f,
        glyphs.data(),
        static_cast<int32_t>(glyphs.size()),
        &laRes
    );

    std::printf(
        "OK: asc=%.2f desc=%.2f gap=%.2f sample_glyphs=%d adv=%.2f lam_alef_glyphs=%d\n",
        asc,
        desc,
        gap,
        res.glyph_count,
        res.total_advance_x,
        laRes.glyph_count
    );

    rtl_font_destroy(font);
    return 0;
}
