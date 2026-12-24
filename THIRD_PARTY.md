# Third-party software in this package

## vgmstream (r2117)
`vgmstream/` holds vgmstream's command-line decoder and the libraries it loads. Titus Drops In runs it on your PC to turn
Space Marine 2's own Wwise sound files (read from your install) into audio the mod can play.
- vgmstream: Copyright (c) 2008-2025 Adam Gashlin, Fastelbja, Ronny Elfert, bnnm, Christopher Snowhill and others.
  ISC-style licence: see `vgmstream/COPYING`. Source: https://github.com/vgmstream/vgmstream
- Bundled codec libraries (as shipped with vgmstream's Windows build): libvorbis (BSD), libmpg123 (LGPL-2.1),
  libspeex (BSD), libcelt (BSD), libg719_decode, libatrac9 (MIT), FFmpeg's avcodec/avformat/avutil/swresample
  (LGPL-2.1+; source at https://ffmpeg.org). These are unmodified dynamic libraries; replace them with your own builds if you wish.

No Space Marine 2 or Risk of Rain 2 files are included.
