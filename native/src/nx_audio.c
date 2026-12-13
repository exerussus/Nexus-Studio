/*
    Sound of the audio module (built with NX_AUDIO=ON, which also turns SDL's audio on).

    No mixer of our own: SDL mixes every audio stream bound to a device. A voice is one stream; playing a clip
    clears the stream, queues the clip's samples (no copy) and sets the gain and the speed (pitch). Clips are
    decoded once, at load, into one format (float, stereo, 48 kHz); a stream converts to the device's format.

    The device is opened on the first sound and closed by the managed side after some silence
    (nx_audio_close_device): an open device keeps SDL's audio thread waking for every buffer (6 % of a core on a
    mid-range phone). Opening takes 20-60 ms on Android, so it runs on a thread of its own: the sound is queued at
    once and starts when the device is there, and the frame that asked for it is not held up.
*/
#include "nx_core.h"
#include "nx_audio.h"

#include <SDL3/SDL.h>
#include <stdlib.h>
#include <string.h>

/* stb_vorbis, compiled in nx_vorbis.c */
int stb_vorbis_decode_memory(const unsigned char* mem, int len, int* channels, int* sample_rate, short** output);

#define NX_AUDIO_MAX_VOICES 64

typedef struct nx_clip_slot {
    float* pcm;           /* NULL: free slot */
    int32_t bytes;
} nx_clip_slot;

typedef struct nx_voice {
    SDL_AudioStream* stream;
    uint32_t clip;        /* the clip it plays (0: none) */
    uint64_t started;     /* play order, to take the oldest when all are busy */
} nx_voice;

static const SDL_AudioSpec nx_mix_spec = { SDL_AUDIO_F32, 2, 48000 };

static struct {
    bool ready;
    SDL_Mutex* lock;          /* the device: opened on a thread, closed on the main one */
    bool opening;
    SDL_AudioDeviceID device;
    nx_voice voices[NX_AUDIO_MAX_VOICES];
    int32_t voice_count;
    nx_clip_slot* clips;
    int32_t clip_cap;
    int32_t clip_count;
    int64_t clip_bytes;
    int64_t plays;
    int32_t opens;
    int32_t last_open_us;
    uint64_t order;
} nx_au;

int32_t nx_audio_init(int32_t voices)
{
    if (nx_au.ready) {
        return 0;
    }

    if (!SDL_InitSubSystem(SDL_INIT_AUDIO)) {
        SDL_Log("nx: audio: %s", SDL_GetError());
        return -1;
    }

    if (voices < 1) {
        voices = 1;
    }

    if (voices > NX_AUDIO_MAX_VOICES) {
        voices = NX_AUDIO_MAX_VOICES;
    }

    for (int32_t i = 0; i < voices; i++) {
        nx_au.voices[i].stream = SDL_CreateAudioStream(&nx_mix_spec, &nx_mix_spec);
        if (!nx_au.voices[i].stream) {
            SDL_Log("nx: audio stream: %s", SDL_GetError());
            voices = i;
            break;
        }
    }

    nx_au.voice_count = voices;
    nx_au.lock = SDL_CreateMutex();
    nx_au.ready = voices > 0 && nx_au.lock != NULL;
    return nx_au.ready ? 0 : -1;
}

void nx_audio_close_device(void)
{
    if (!nx_au.lock) {
        return;
    }

    SDL_LockMutex(nx_au.lock);
    if (nx_au.device && !nx_au.opening) {
        /* closing unbinds the streams; they stay and are bound again on the next open */
        SDL_CloseAudioDevice(nx_au.device);
        nx_au.device = 0;
    }

    SDL_UnlockMutex(nx_au.lock);
}

/* On the opening thread, with nx_au.lock held. */
static bool nx_audio_open_device(void)
{
    if (nx_au.device) {
        return true;
    }

    Uint64 t0 = SDL_GetTicksNS();
    nx_au.device = SDL_OpenAudioDevice(SDL_AUDIO_DEVICE_DEFAULT_PLAYBACK, &nx_mix_spec);
    if (!nx_au.device) {
        SDL_Log("nx: audio device: %s", SDL_GetError());
        return false;
    }

    SDL_AudioStream* streams[NX_AUDIO_MAX_VOICES];
    for (int32_t i = 0; i < nx_au.voice_count; i++) {
        streams[i] = nx_au.voices[i].stream;
    }

    if (!SDL_BindAudioStreams(nx_au.device, streams, nx_au.voice_count)) {
        SDL_Log("nx: audio bind: %s", SDL_GetError());
        SDL_CloseAudioDevice(nx_au.device);
        nx_au.device = 0;
        return false;
    }

    nx_au.opens++;
    nx_au.last_open_us = (int32_t)((SDL_GetTicksNS() - t0) / 1000);
    return true;
}

static int SDLCALL nx_audio_open_thread(void* unused)
{
    (void)unused;
    SDL_LockMutex(nx_au.lock);
    nx_audio_open_device();
    nx_au.opening = false;
    SDL_UnlockMutex(nx_au.lock);
    return 0;
}

/* Starts opening the device unless it is open or opening; false when the thread could not start. */
static bool nx_audio_want_device(void)
{
    bool ok = true;
    SDL_LockMutex(nx_au.lock);
    if (!nx_au.device && !nx_au.opening) {
        SDL_Thread* t = SDL_CreateThread(nx_audio_open_thread, "nx-audio-open", NULL);
        if (t) {
            nx_au.opening = true;
            SDL_DetachThread(t);
        } else {
            ok = nx_audio_open_device(); /* no thread: open here */
        }
    }

    SDL_UnlockMutex(nx_au.lock);
    return ok;
}

void nx_audio_stop_all(void)
{
    for (int32_t i = 0; i < nx_au.voice_count; i++) {
        SDL_ClearAudioStream(nx_au.voices[i].stream);
        nx_au.voices[i].clip = 0;
    }
}

void nx_audio_shutdown(void)
{
    if (!nx_au.ready) {
        return;
    }

    /* an opening in flight finishes first */
    for (;;) {
        SDL_LockMutex(nx_au.lock);
        bool opening = nx_au.opening;
        SDL_UnlockMutex(nx_au.lock);
        if (!opening) {
            break;
        }

        SDL_Delay(1);
    }

    nx_audio_close_device();
    SDL_DestroyMutex(nx_au.lock);
    for (int32_t i = 0; i < nx_au.voice_count; i++) {
        SDL_DestroyAudioStream(nx_au.voices[i].stream);
    }

    for (int32_t i = 0; i < nx_au.clip_cap; i++) {
        SDL_free(nx_au.clips[i].pcm);
    }

    SDL_free(nx_au.clips);
    memset(&nx_au, 0, sizeof(nx_au));
    SDL_QuitSubSystem(SDL_INIT_AUDIO);
}

/* WAV or OGG by its signature, converted to the mixing format. */
static float* nx_decode(const uint8_t* data, size_t size, int32_t* out_bytes)
{
    SDL_AudioSpec spec;
    uint8_t* raw = NULL;
    int raw_len = 0;
    bool from_sdl = false;
    short* ogg = NULL;

    if (size >= 12 && memcmp(data, "RIFF", 4) == 0 && memcmp(data + 8, "WAVE", 4) == 0) {
        Uint32 len = 0;
        SDL_IOStream* io = SDL_IOFromConstMem(data, size);
        if (!io || !SDL_LoadWAV_IO(io, true, &spec, &raw, &len)) {
            SDL_Log("nx: wav: %s", SDL_GetError());
            return NULL;
        }

        raw_len = (int)len;
        from_sdl = true;
    } else if (size >= 4 && memcmp(data, "OggS", 4) == 0) {
        int channels = 0, rate = 0;
        int frames = stb_vorbis_decode_memory(data, (int)size, &channels, &rate, &ogg);
        if (frames <= 0 || !ogg) {
            SDL_Log("nx: ogg: cannot decode");
            return NULL;
        }

        spec.format = SDL_AUDIO_S16;
        spec.channels = channels;
        spec.freq = rate;
        raw = (uint8_t*)ogg;
        raw_len = frames * channels * (int)sizeof(short);
    } else {
        SDL_Log("nx: audio: neither WAV nor OGG");
        return NULL;
    }

    uint8_t* out = NULL;
    int out_len = 0;
    bool ok = SDL_ConvertAudioSamples(&spec, raw, raw_len, &nx_mix_spec, &out, &out_len);
    if (from_sdl) {
        SDL_free(raw);
    } else {
        free(ogg); /* stb_vorbis allocates with malloc */
    }

    if (!ok) {
        SDL_Log("nx: audio convert: %s", SDL_GetError());
        return NULL;
    }

    *out_bytes = out_len;
    return (float*)out;
}

uint32_t nx_clip_load(const void* data, size_t size)
{
    int32_t bytes = 0;
    float* pcm = nx_decode((const uint8_t*)data, size, &bytes);
    if (!pcm) {
        return 0;
    }

    int32_t slot = -1;
    for (int32_t i = 0; i < nx_au.clip_cap; i++) {
        if (!nx_au.clips[i].pcm) {
            slot = i;
            break;
        }
    }

    if (slot < 0) {
        int32_t cap = nx_au.clip_cap ? nx_au.clip_cap * 2 : 16;
        nx_clip_slot* grown = (nx_clip_slot*)SDL_realloc(nx_au.clips, (size_t)cap * sizeof(nx_clip_slot));
        if (!grown) {
            SDL_free(pcm);
            return 0;
        }

        memset(grown + nx_au.clip_cap, 0, (size_t)(cap - nx_au.clip_cap) * sizeof(nx_clip_slot));
        slot = nx_au.clip_cap;
        nx_au.clips = grown;
        nx_au.clip_cap = cap;
    }

    nx_au.clips[slot].pcm = pcm;
    nx_au.clips[slot].bytes = bytes;
    nx_au.clip_count++;
    nx_au.clip_bytes += bytes;
    return (uint32_t)slot + 1;
}

void nx_clip_free(uint32_t clip)
{
    if (clip == 0 || (int32_t)clip > nx_au.clip_cap || !nx_au.clips[clip - 1].pcm) {
        return;
    }

    /* a voice still reading the samples stops first: they are queued without a copy */
    for (int32_t i = 0; i < nx_au.voice_count; i++) {
        if (nx_au.voices[i].clip == clip) {
            SDL_ClearAudioStream(nx_au.voices[i].stream);
            nx_au.voices[i].clip = 0;
        }
    }

    nx_clip_slot* c = &nx_au.clips[clip - 1];
    nx_au.clip_bytes -= c->bytes;
    nx_au.clip_count--;
    SDL_free(c->pcm);
    c->pcm = NULL;
    c->bytes = 0;
}

int32_t nx_clip_ms(uint32_t clip)
{
    if (clip == 0 || (int32_t)clip > nx_au.clip_cap || !nx_au.clips[clip - 1].pcm) {
        return 0;
    }

    return (int32_t)((int64_t)nx_au.clips[clip - 1].bytes * 1000 / (nx_mix_spec.freq * nx_mix_spec.channels * (int32_t)sizeof(float)));
}

int32_t nx_voice_play(uint32_t clip, float gain, float ratio)
{
    if (!nx_au.ready || clip == 0 || (int32_t)clip > nx_au.clip_cap || !nx_au.clips[clip - 1].pcm) {
        return -1;
    }

    if (!nx_audio_want_device()) {
        return -1;
    }

    /* a silent voice, otherwise the one that started first */
    int32_t pick = 0;
    for (int32_t i = 0; i < nx_au.voice_count; i++) {
        nx_voice* v = &nx_au.voices[i];
        if (SDL_GetAudioStreamQueued(v->stream) <= 0) {
            pick = i;
            break;
        }

        if (v->started < nx_au.voices[pick].started) {
            pick = i;
        }
    }

    nx_voice* v = &nx_au.voices[pick];
    SDL_ClearAudioStream(v->stream);
    SDL_SetAudioStreamGain(v->stream, gain);
    SDL_SetAudioStreamFrequencyRatio(v->stream, ratio > 0.01f ? ratio : 1.0f);
    nx_clip_slot* c = &nx_au.clips[clip - 1];
    if (!SDL_PutAudioStreamDataNoCopy(v->stream, c->pcm, c->bytes, NULL, NULL)) {
        SDL_Log("nx: audio queue: %s", SDL_GetError());
        return -1;
    }

    /* the stream holds back a tail for resampling until it is flushed */
    SDL_FlushAudioStream(v->stream);
    v->clip = clip;
    v->started = ++nx_au.order;
    nx_au.plays++;
    return pick;
}

int32_t nx_audio_playing(void)
{
    int32_t n = 0;
    for (int32_t i = 0; i < nx_au.voice_count; i++) {
        if (nx_au.voices[i].clip != 0) {
            if (SDL_GetAudioStreamQueued(nx_au.voices[i].stream) > 0) {
                n++;
            } else {
                nx_au.voices[i].clip = 0;
            }
        }
    }

    return n;
}

void nx_audio_counts(nx_audio_stats* out)
{
    out->ready = nx_au.ready ? 1 : 0;
    if (nx_au.lock) {
        SDL_LockMutex(nx_au.lock);
    }

    out->device_open = nx_au.device || nx_au.opening ? 1 : 0;
    if (nx_au.lock) {
        SDL_UnlockMutex(nx_au.lock);
    }

    out->voices = nx_au.voice_count;
    out->playing = nx_audio_playing();
    out->clips = nx_au.clip_count;
    out->opens = nx_au.opens;
    out->clip_bytes = nx_au.clip_bytes;
    out->plays = nx_au.plays;
    out->last_open_us = nx_au.last_open_us;
    out->pad = 0;
}
