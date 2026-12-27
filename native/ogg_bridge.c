/* Lilier Audio - Windows x64 streaming Ogg Vorbis adapter.
   Each handle belongs to one caller. The caller owns the temporary output
   pathname and decides whether to commit it after a successful close. */
#ifndef WIN32_LEAN_AND_MEAN
#define WIN32_LEAN_AND_MEAN
#endif
#include <windows.h>
#include <stdint.h>
#include <stdlib.h>
#include <string.h>
#include <math.h>
#include <ogg/ogg.h>
#include <vorbis/vorbisenc.h>

#define EXPORT __declspec(dllexport)
#define CHUNK 4096
#define MAX_CALL_FRAMES (1024 * 1024)
#define MAX_PACKET_BYTES (1024 * 1024)
#define MAX_SETUP_BYTES (128 * 1024)
#define MAX_PAGE_BYTES (27 + 255 + 255 * 255)

typedef struct {
    HANDLE file;
    vorbis_info info;
    vorbis_comment tags;
    vorbis_dsp_state dsp;
    vorbis_block block;
    ogg_stream_state stream;
    ogg_sync_state sync;
    int failed, eos;
    int64_t frames;

    /* Decoder-only state. */
    int serial, partial_bytes;
    uint32_t page_number;
    int64_t total, file_size, page_bytes, last_position;
} Codec;

static Codec *allocate_codec(void) {
    Codec *s = (Codec *)calloc(1, sizeof(*s));
    if (s) {
        s->file = INVALID_HANDLE_VALUE;
        vorbis_info_init(&s->info);
        vorbis_comment_init(&s->tags);
    }
    return s;
}

/* All Xiph state records start zeroed. Clear dependent records first. */
static int release_codec(Codec *s) {
    if (!s) return 0;
    int error = s->file != INVALID_HANDLE_VALUE && !CloseHandle(s->file);
    ogg_sync_clear(&s->sync);
    ogg_stream_clear(&s->stream);
    vorbis_block_clear(&s->block);
    vorbis_dsp_clear(&s->dsp);
    vorbis_comment_clear(&s->tags);
    vorbis_info_clear(&s->info);
    free(s);
    return error ? -1 : 0;
}

static int write_bytes(HANDLE file, const unsigned char *p, long size) {
    DWORD n;
    return size == 0 || (size > 0 && WriteFile(file, p, (DWORD)size, &n, NULL) && n == (DWORD)size);
}

/* Force a boundary only after the three header packets and at EOF. */
static int emit_pages(Codec *s, int flush) {
    ogg_page page;
    for (;;) {
        int got = flush ? ogg_stream_flush(&s->stream, &page) : ogg_stream_pageout(&s->stream, &page);
        if (!got) return 1;
        if (got < 0 || s->eos || !write_bytes(s->file, page.header, page.header_len) ||
            !write_bytes(s->file, page.body, page.body_len)) return 0;
        if (ogg_page_eos(&page)) {
            if (ogg_page_granulepos(&page) != s->frames) return 0;
            s->eos = 1;
        }
    }
}

static int encode_blocks(Codec *s) {
    for (;;) {
        int got = vorbis_analysis_blockout(&s->dsp, &s->block);
        if (!got) return 1;
        if (got < 0 || vorbis_analysis(&s->block, NULL) ||
            vorbis_bitrate_addblock(&s->block)) return 0;
        for (;;) {
            ogg_packet packet;
            got = vorbis_bitrate_flushpacket(&s->dsp, &packet);
            if (!got) break;
            if (got < 0 || ogg_stream_packetin(&s->stream, &packet) ||
                !emit_pages(s, 0)) return 0;
        }
    }
}

EXPORT void *__cdecl la_writer_open(const wchar_t *path, int rate, int channels, int kbps, int serial) {
    if (!path || !*path || rate < 8000 || rate > 192000 || channels < 1 || channels > 2 ||
        kbps < 8 || kbps > 1024) return NULL;
    Codec *s = allocate_codec();
    if (!s) return NULL;
    ogg_packet id, comments, setup;
    /* Select the nominal target, then disable rate management. This is VBR. */
    if (vorbis_encode_setup_managed(&s->info, channels, rate, -1, kbps * 1000L, -1) ||
        vorbis_encode_ctl(&s->info, OV_ECTL_RATEMANAGE2_SET, NULL) ||
        vorbis_encode_setup_init(&s->info) || s->info.bitrate_nominal != kbps * 1000L ||
        vorbis_analysis_init(&s->dsp, &s->info) ||
        vorbis_block_init(&s->dsp, &s->block) ||
        ogg_stream_init(&s->stream, serial) ||
        vorbis_analysis_headerout(&s->dsp, &s->tags, &id, &comments, &setup) ||
        ogg_stream_packetin(&s->stream, &id) ||
        ogg_stream_packetin(&s->stream, &comments) ||
        ogg_stream_packetin(&s->stream, &setup)) {
        release_codec(s);
        SetLastError(ERROR_NOT_SUPPORTED);
        return NULL;
    }

    s->file = CreateFileW(path, GENERIC_WRITE, 0, NULL, CREATE_NEW,
                          FILE_ATTRIBUTE_NORMAL | FILE_FLAG_SEQUENTIAL_SCAN, NULL);
    if (s->file == INVALID_HANDLE_VALUE || !emit_pages(s, 1)) {
        DWORD err = GetLastError();
        release_codec(s);
        SetLastError(err);
        return NULL;
    }
    return s;
}

EXPORT int __cdecl la_write(void *handle, const float *interleaved, int frames) {
    Codec *s = (Codec *)handle;
    if (!s || s->failed || s->eos) return -1;
    if (frames < 0 || frames > MAX_CALL_FRAMES || (frames && !interleaved)) goto error;
    while (frames > 0) {
        int n = frames > CHUNK ? CHUNK : frames;
        float **pcm = vorbis_analysis_buffer(&s->dsp, n);
        if (!pcm) goto error;
        for (int i = 0; i < n; i++) {
            for (int c = 0; c < s->info.channels; c++) {
                float x = *interleaved++;
                pcm[c][i] = !isfinite(x) ? 0.f : x < -1.f ? -1.f : x > 1.f ? 1.f : x;
            }
        }
        s->frames += n;
        if (vorbis_analysis_wrote(&s->dsp, n) || !encode_blocks(s)) goto error;
        frames -= n;
    }
    return 0;
error:
    s->failed = 1;
    return -1;
}

EXPORT int __cdecl la_writer_close(void *handle) {
    Codec *s = (Codec *)handle;
    if (!s) return -1;
    int ok = !s->failed && s->frames > 0 && !vorbis_analysis_wrote(&s->dsp, 0) &&
             encode_blocks(s) && emit_pages(s, 1) && s->eos && FlushFileBuffers(s->file);
    int closed = release_codec(s);
    return ok && closed == 0 ? 0 : -1;
}

/* An Ogg page cannot exceed 65,307 bytes. Look only in this bounded suffix,
   require a valid checksum and a final page ending precisely at file end.
   The sequential pass verifies the serial and all intermediate pages. */
static int read_tail(Codec *s) {
    LARGE_INTEGER size, position;
    if (!GetFileSizeEx(s->file, &size) || size.QuadPart < 27 ||
        size.QuadPart > INT64_C(64) * 1024 * 1024 * 1024) return 0;
    s->file_size = size.QuadPart;
    int n = size.QuadPart > MAX_PAGE_BYTES ? MAX_PAGE_BYTES : (int)size.QuadPart;
    position.QuadPart = size.QuadPart - n;
    if (!SetFilePointerEx(s->file, position, NULL, FILE_BEGIN)) return 0;
    unsigned char *buf = (unsigned char *)malloc((size_t)n);
    if (!buf) return 0;
    DWORD read;
    int found = 0;
    if (ReadFile(s->file, buf, (DWORD)n, &read, NULL) && read == (DWORD)n) {
        for (int start = n - 27; start >= 0; start--) {
            unsigned char *h = buf + start;
            if (memcmp(h, "OggS", 4) || h[4] != 0 || !(h[5] & 4)) continue;
            int header = 27 + h[26], body = 0;
            if (start + header > n) continue;
            for (int i = 27; i < header; i++) body += h[i];
            if (start + header + body != n) continue;
            ogg_page page = { h, header, h + header, body };
            unsigned char crc[4];
            memcpy(crc, h + 22, 4);
            ogg_page_checksum_set(&page);
            if (memcmp(crc, h + 22, 4)) {
                memcpy(h + 22, crc, 4);
                continue;
            }
            s->serial = ogg_page_serialno(&page);
            s->total = ogg_page_granulepos(&page);
            found = s->total > 0;
            break;
        }
    }
    free(buf);
    position.QuadPart = 0;
    return found && SetFilePointerEx(s->file, position, NULL, FILE_BEGIN);
}

static int next_page(Codec *s) {
    ogg_page page;
    for (;;) {
        int result = ogg_sync_pageout(&s->sync, &page);
        if (result < 0) return 0; /* sync loss or bad CRC */
        if (result > 0) break;
        char *buf = ogg_sync_buffer(&s->sync, 16384);
        DWORD bytes;
        if (!buf || !ReadFile(s->file, buf, 16384, &bytes, NULL) || !bytes ||
            ogg_sync_wrote(&s->sync, (long)bytes)) return 0;
    }

    s->page_bytes += page.header_len + page.body_len;
    int first = s->page_number == 0;
    int64_t granule = ogg_page_granulepos(&page);
    if (ogg_page_version(&page) || (page.header[5] & 0xf8) ||
        ogg_page_serialno(&page) != s->serial ||
        (uint32_t)ogg_page_pageno(&page) != s->page_number ||
        !!ogg_page_bos(&page) != first ||
        !!ogg_page_continued(&page) != !!s->partial_bytes ||
        !!ogg_page_eos(&page) != (s->page_bytes == s->file_size) ||
        granule < -1 || granule > s->total ||
        (granule >= 0 && granule < s->last_position)) return 0;
    if (first && (granule != 0 || ogg_page_packets(&page) != 1 || page.body_len != 30)) return 0;
    if (granule >= 0) s->last_position = granule;
    s->page_number++;

    /* Bound incomplete packets before libogg appends their data. */
    for (int i = 27; i < page.header_len; i++) {
        s->partial_bytes += page.header[i];
        if (s->partial_bytes > MAX_PACKET_BYTES) return 0;
        if (page.header[i] < 255) s->partial_bytes = 0;
    }
    if (ogg_page_eos(&page) && (s->partial_bytes || granule != s->total)) return 0;
    return ogg_stream_pagein(&s->stream, &page) == 0;
}

static int next_packet(Codec *s, ogg_packet *packet) {
    for (;;) {
        int got = ogg_stream_packetout(&s->stream, packet);
        if (got > 0) return packet->bytes > 0 && packet->bytes <= MAX_PACKET_BYTES;
        if (got < 0 || s->page_bytes == s->file_size || !next_page(s)) return 0;
    }
}

EXPORT void *__cdecl la_reader_open(const wchar_t *path, int *rate, int *channels, int64_t *frames) {
    if (!path || !*path || !rate || !channels || !frames) return NULL;
    *frames = -1;
    *rate = *channels = 0;
    Codec *s = allocate_codec();
    if (!s) return NULL;
    s->file = CreateFileW(path, GENERIC_READ, FILE_SHARE_READ, NULL, OPEN_EXISTING,
                         FILE_ATTRIBUTE_NORMAL | FILE_FLAG_SEQUENTIAL_SCAN, NULL);
    if (s->file == INVALID_HANDLE_VALUE) {
        DWORD err = GetLastError();
        release_codec(s);
        SetLastError(err);
        return NULL;
    }
    if (!read_tail(s) || ogg_sync_init(&s->sync) ||
        ogg_stream_init(&s->stream, s->serial)) goto error;
    for (int i = 0; i < 3; i++) {
        ogg_packet packet;
        if (!next_packet(s, &packet) || packet.e_o_s ||
            packet.packet[0] != 1 + i * 2 ||
            (i == 2 && packet.bytes > MAX_SETUP_BYTES) ||
            vorbis_synthesis_headerin(&s->info, &s->tags, &packet)) goto error;
        if (!i && (s->info.rate < 8000 || s->info.rate > 192000 ||
                   s->info.channels < 1 || s->info.channels > 8 ||
                   s->total > INT64_C(7) * 86400 * s->info.rate)) goto error;
    }
    if (vorbis_synthesis_init(&s->dsp, &s->info) ||
        vorbis_block_init(&s->dsp, &s->block)) goto error;
    *rate = s->info.rate;
    *channels = s->info.channels;
    *frames = s->total;
    return s;
error:
    release_codec(s);
    SetLastError(ERROR_INVALID_DATA);
    return NULL;
}

EXPORT int __cdecl la_read(void *handle, float *interleaved, int maxframes) {
    Codec *s = (Codec *)handle;
    if (!s || s->failed || maxframes < 0 || maxframes > MAX_CALL_FRAMES ||
        (maxframes && !interleaved)) return -1;
    int done = 0;
    while (done < maxframes) {
        float **pcm = NULL;
        int n = vorbis_synthesis_pcmout(&s->dsp, &pcm);
        if (n < 0 || n > s->total - s->frames) goto error;
        if (n) {
            if (n > maxframes - done) n = maxframes - done;
            for (int i = 0; i < n; i++) {
                for (int c = 0; c < s->info.channels; c++) {
                    float x = pcm[c][i];
                    if (!isfinite(x)) goto error;
                    *interleaved++ = x;
                }
            }
            if (vorbis_synthesis_read(&s->dsp, n)) goto error;
            done += n;
            s->frames += n;
        } else if (s->eos) {
            if (s->frames != s->total) goto error;
            break;
        } else {
            ogg_packet packet;
            if (!next_packet(s, &packet) || vorbis_synthesis(&s->block, &packet) ||
                vorbis_synthesis_blockin(&s->dsp, &s->block)) goto error;
            /* Passing the original EOS packet and granule to libvorbis trims
               overlap padding. Never drop a block just because EOS was seen. */
            if (packet.e_o_s) {
                if (packet.granulepos != s->total || s->page_bytes != s->file_size ||
                    s->frames + vorbis_synthesis_pcmout(&s->dsp, NULL) != s->total) goto error;
                s->eos = 1;
            }
        }
    }
    return done;
error:
    s->failed = 1;
    return -1;
}

EXPORT void __cdecl la_reader_close(void *handle) {
    release_codec((Codec *)handle);
}
