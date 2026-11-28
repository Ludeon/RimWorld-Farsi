#pragma once
#include <stdint.h>

#ifdef _WIN32
#  ifdef RTL_SHAPER_EXPORTS
#    define RTL_EXPORT __declspec(dllexport)
#  else
#    define RTL_EXPORT __declspec(dllimport)
#  endif
#else
#  define RTL_EXPORT __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

typedef struct RtlGlyphOut {
    uint32_t glyph_id;
    uint32_t cluster;     /* 0-based UTF-16 code unit index in input text */
    float x_offset;       /* scaled to requested pixel_size (OpenType +right) */
    float y_offset;       /* scaled to requested pixel_size (OpenType +up) */
    float x_advance;      /* scaled to requested pixel_size */
    float y_advance;
    uint8_t is_rtl;       /* 1 if inside RTL visual run, 0 if LTR */
    uint8_t reserved[3];
} RtlGlyphOut;

typedef struct RtlShapeResult {
    int32_t glyph_count;  /* total glyphs required (always populated even when max_glyphs is smaller) */
    float total_advance_x;
    int32_t base_is_rtl;  /* 1 if resolved UAX #9 P2/P3 base direction is RTL, 0 otherwise */
} RtlShapeResult;

RTL_EXPORT int32_t rtl_shaper_api_version(void);
RTL_EXPORT void* rtl_font_create(const uint8_t* ttf_bytes, int32_t length);
RTL_EXPORT void rtl_font_destroy(void* font);
RTL_EXPORT int32_t rtl_font_get_metrics(
    void* font,
    float pixel_size,
    float* out_ascender,
    float* out_descender,
    float* out_line_gap
);
RTL_EXPORT int32_t rtl_shape_line(
    void* font,
    const uint16_t* utf16_text,
    int32_t length,
    int32_t base_dir_override, /* -1 = UAX #9 P2/P3 auto, 0 = force LTR, 1 = force RTL */
    float pixel_size,
    RtlGlyphOut* out_glyphs,
    int32_t max_glyphs,
    RtlShapeResult* out_result
);

#ifdef __cplusplus
}
#endif
