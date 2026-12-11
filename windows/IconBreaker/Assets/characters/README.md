# Character packs

Character assets are local animation packs selected in the game settings. Each folder contains a `manifest.json` describing its idle, left/right movement, and catch frames. The app currently includes `cxk-ball`, `deepseek-whale`, and `naiwa-chatpet`.

The blue whale-maid pack ("大肥鱼") was generated as transparent sprites from the user's supplied front, side, and back reference images. The cxk pack retains the original PNG frames and includes the upstream MIT license and attribution.

The NaiWaChatPet pack ("奶娃") uses project-authored renders: a white-background studio shot was matted out for idle, a transparent render for movement, and a 64-frame GIF sampled into a 16-frame catch animation. All frames are cropped to the alpha bounding box, ground-aligned, and normalized onto a 420×560 canvas. `laugh.wav` is the catch sound, cut from the author's own screen recording. See `naiwa-chatpet/ASSET-NOTICE.md` for the source files and processing steps.
