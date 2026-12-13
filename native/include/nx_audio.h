/*
    Nexus Studio audio module, native part (built into nx_core when NX_AUDIO=ON).
    C# mirror: src/AppCore.Audio/NxAudio.cs.
*/
#ifndef NX_AUDIO_H
#define NX_AUDIO_H

#include <stddef.h>
#include <stdint.h>

#if defined(_WIN32)
#define NX_AUDIO_API
#else
#define NX_AUDIO_API __attribute__((visibility("default")))
#endif

#ifdef __cplusplus
extern "C" {
#endif

/* 48 bytes */
typedef struct nx_audio_stats {
    int32_t ready;        /* nx_audio_init succeeded */
    int32_t device_open;  /* the output device is open (it closes after silence) */
    int32_t voices;
    int32_t playing;      /* voices with samples still queued */
    int32_t clips;
    int32_t opens;        /* times the device was opened */
    int64_t clip_bytes;   /* decoded samples held */
    int64_t plays;
    int32_t last_open_us; /* how long the last opening of the device took (the delay of the first sound after silence) */
    int32_t pad;
} nx_audio_stats;

/* Starts SDL's audio and makes the voices (1..64). 0 on success. The device opens on the first sound. */
NX_AUDIO_API int32_t nx_audio_init(int32_t voices);
NX_AUDIO_API void nx_audio_shutdown(void);
/* Decodes a WAV or OGG file (by its signature) into a clip; 0 on failure (the reason is in the log). */
NX_AUDIO_API uint32_t nx_clip_load(const void* data, size_t size);
NX_AUDIO_API void nx_clip_free(uint32_t clip);
/* Length of a clip at normal speed, in milliseconds. */
NX_AUDIO_API int32_t nx_clip_ms(uint32_t clip);
/* Plays a clip on a free voice (or the oldest); gain 1 = as recorded, ratio 1 = normal speed. The voice, or -1. */
NX_AUDIO_API int32_t nx_voice_play(uint32_t clip, float gain, float ratio);
NX_AUDIO_API void nx_audio_stop_all(void);
/* Voices still playing. */
NX_AUDIO_API int32_t nx_audio_playing(void);
/* Closes the output device after silence; the next sound opens it again. */
NX_AUDIO_API void nx_audio_close_device(void);
NX_AUDIO_API void nx_audio_counts(nx_audio_stats* out);

#ifdef __cplusplus
}
#endif

#endif
