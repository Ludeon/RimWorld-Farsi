#include "rtl_shaper.h"

#include <hb.h>
#include <hb-ot.h>
extern "C" {
#include <SheenBidi.h>
}

#include <vector>
#include <cstring>

namespace {

struct RtlFontHandle {
    hb_blob_t* blob = nullptr;
    hb_face_t* face = nullptr;
    hb_font_t* font = nullptr;
    float upem = 1000.0f;
};

struct ScopedHbBuffer {
    hb_buffer_t* buf = nullptr;
    ScopedHbBuffer() : buf(hb_buffer_create()) {}
    ~ScopedHbBuffer() {
        if (buf) hb_buffer_destroy(buf);
    }
    ScopedHbBuffer(const ScopedHbBuffer&) = delete;
    ScopedHbBuffer& operator=(const ScopedHbBuffer&) = delete;
};

} // namespace

extern "C" {

int32_t rtl_shaper_api_version(void) {
    return 1;
}

void* rtl_font_create(const uint8_t* ttf_bytes, int32_t length) {
    if (!ttf_bytes || length <= 0) return nullptr;

    hb_blob_t* blob = hb_blob_create(
        reinterpret_cast<const char*>(ttf_bytes),
        static_cast<unsigned int>(length),
        HB_MEMORY_MODE_DUPLICATE,
        nullptr,
        nullptr
    );
    if (!blob) return nullptr;

    hb_face_t* face = hb_face_create(blob, 0);
    if (!face || face == hb_face_get_empty()) {
        if (face) hb_face_destroy(face);
        hb_blob_destroy(blob);
        return nullptr;
    }

    hb_font_t* font = hb_font_create(face);
    if (!font || font == hb_font_get_empty()) {
        if (font) hb_font_destroy(font);
        hb_face_destroy(face);
        hb_blob_destroy(blob);
        return nullptr;
    }

    hb_ot_font_set_funcs(font);
    unsigned int upem = hb_face_get_upem(face);
    if (upem == 0) upem = 1000;
    hb_font_set_scale(font, static_cast<int>(upem), static_cast<int>(upem));

    auto* handle = new RtlFontHandle();
    handle->blob = blob;
    handle->face = face;
    handle->font = font;
    handle->upem = static_cast<float>(upem);
    return handle;
}

void rtl_font_destroy(void* raw) {
    auto* handle = static_cast<RtlFontHandle*>(raw);
    if (!handle) return;
    if (handle->font) hb_font_destroy(handle->font);
    if (handle->face) hb_face_destroy(handle->face);
    if (handle->blob) hb_blob_destroy(handle->blob);
    delete handle;
}

int32_t rtl_font_get_metrics(
    void* raw,
    float pixel_size,
    float* out_ascender,
    float* out_descender,
    float* out_line_gap
) {
    auto* handle = static_cast<RtlFontHandle*>(raw);
    if (!handle || !handle->font || pixel_size <= 0.0f) return 0;

    hb_font_extents_t ext{};
    if (!hb_font_get_h_extents(handle->font, &ext)) return 0;

    const float scale = pixel_size / handle->upem;
    if (out_ascender) *out_ascender = static_cast<float>(ext.ascender) * scale;
    if (out_descender) *out_descender = static_cast<float>(ext.descender) * scale;
    if (out_line_gap) *out_line_gap = static_cast<float>(ext.line_gap) * scale;
    return 1;
}

int32_t rtl_shape_line(
    void* raw,
    const uint16_t* utf16_text,
    int32_t length,
    int32_t base_dir_override,
    float pixel_size,
    RtlGlyphOut* out_glyphs,
    int32_t max_glyphs,
    RtlShapeResult* out_result
) {
    if (out_result) {
        out_result->glyph_count = 0;
        out_result->total_advance_x = 0.0f;
        out_result->base_is_rtl = 0;
    }

    auto* handle = static_cast<RtlFontHandle*>(raw);
    if (!handle || !handle->font || !utf16_text || length < 0 || pixel_size <= 0.0f) {
        return 0;
    }
    if (length == 0) {
        return 1;
    }

    SBCodepointSequence seq{};
    seq.stringEncoding = SBStringEncodingUTF16;
    seq.stringBuffer = const_cast<uint16_t*>(utf16_text);
    seq.stringLength = static_cast<SBUInteger>(length);

    SBAlgorithmRef algo = SBAlgorithmCreate(&seq);
    if (!algo) return 0;

    SBLevel requestedBase = SBLevelDefaultLTR;
    if (base_dir_override == 1) requestedBase = 1;
    else if (base_dir_override == 0) requestedBase = 0;

    SBParagraphRef para = SBAlgorithmCreateParagraph(algo, 0, static_cast<SBUInteger>(length), requestedBase);
    if (!para) {
        SBAlgorithmRelease(algo);
        return 0;
    }

    SBLevel resolvedBase = SBParagraphGetBaseLevel(para);
    SBLineRef line = SBParagraphCreateLine(para, 0, static_cast<SBUInteger>(length));
    if (!line) {
        SBParagraphRelease(para);
        SBAlgorithmRelease(algo);
        return 0;
    }

    SBUInteger runCount = SBLineGetRunCount(line);
    const SBRun* runs = SBLineGetRunsPtr(line);

    const float scale = pixel_size / handle->upem;
    static const hb_language_t fa_lang = hb_language_from_string("fa", 2);
    static const hb_language_t en_lang = hb_language_from_string("en", 2);

    std::vector<RtlGlyphOut> collected;
    collected.reserve(static_cast<size_t>(length) + 8);
    float totalAdv = 0.0f;

    ScopedHbBuffer hbBuf;
    for (SBUInteger r = 0; r < runCount; r++) {
        const SBRun& run = runs[r];
        if (run.length == 0) continue;

        const bool isRunRtl = (run.level & 1) != 0;
        hb_buffer_reset(hbBuf.buf);
        hb_buffer_set_cluster_level(hbBuf.buf, HB_BUFFER_CLUSTER_LEVEL_MONOTONE_CHARACTERS);
        hb_buffer_add_utf16(
            hbBuf.buf,
            utf16_text,
            length,
            static_cast<unsigned int>(run.offset),
            static_cast<int>(run.length)
        );
        hb_buffer_set_direction(hbBuf.buf, isRunRtl ? HB_DIRECTION_RTL : HB_DIRECTION_LTR);
        hb_buffer_set_language(hbBuf.buf, isRunRtl ? fa_lang : en_lang);
        hb_buffer_guess_segment_properties(hbBuf.buf);

        hb_shape(handle->font, hbBuf.buf, nullptr, 0);

        unsigned int glyphCount = 0;
        const hb_glyph_info_t* infos = hb_buffer_get_glyph_infos(hbBuf.buf, &glyphCount);
        const hb_glyph_position_t* pos = hb_buffer_get_glyph_positions(hbBuf.buf, &glyphCount);

        for (unsigned int g = 0; g < glyphCount; g++) {
            RtlGlyphOut out{};
            out.glyph_id = infos[g].codepoint;
            out.cluster = infos[g].cluster;
            out.x_offset = static_cast<float>(pos[g].x_offset) * scale;
            out.y_offset = static_cast<float>(pos[g].y_offset) * scale;
            out.x_advance = static_cast<float>(pos[g].x_advance) * scale;
            out.y_advance = static_cast<float>(pos[g].y_advance) * scale;
            out.is_rtl = isRunRtl ? 1 : 0;
            totalAdv += out.x_advance;
            collected.push_back(out);
        }
    }

    SBLineRelease(line);
    SBParagraphRelease(para);
    SBAlgorithmRelease(algo);

    if (out_result) {
        out_result->glyph_count = static_cast<int32_t>(collected.size());
        out_result->total_advance_x = totalAdv;
        out_result->base_is_rtl = (resolvedBase & 1) != 0 ? 1 : 0;
    }

    if (out_glyphs && max_glyphs > 0 && !collected.empty()) {
        int32_t copyCount = static_cast<int32_t>(collected.size());
        if (copyCount > max_glyphs) copyCount = max_glyphs;
        std::memcpy(out_glyphs, collected.data(), static_cast<size_t>(copyCount) * sizeof(RtlGlyphOut));
    }

    return 1;
}

} // extern "C"
