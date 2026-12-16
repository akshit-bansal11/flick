//! The video source: Windows.Graphics.Capture frames of a monitor, a window or a region, paced
//! to a constant frame rate. Graphics Capture only delivers changed frames, so the pacing loop
//! repeats the last one; timestamps are frame slots on the recording clock.

use crate::geometry::PixelRect;
use crate::record::mixer::HNS;

/// Frames per second of every recording.
pub const FPS: u32 = 30;

/// The frame slot that time `ts_hns` (relative to the recording start) falls in.
pub fn frame_index(ts_hns: i64, fps: u32) -> i64 {
    ts_hns.max(0) * i64::from(fps.max(1)) / HNS
}

/// Scale and top-left offset that fit `src` inside `dst`, keeping its shape and centring it
/// (letterbox or pillarbox).
pub fn fit(src: (u32, u32), dst: (u32, u32)) -> (f64, (u32, u32)) {
    if src.0 == 0 || src.1 == 0 {
        return (1.0, (0, 0));
    }
    let s = (f64::from(dst.0) / f64::from(src.0)).min(f64::from(dst.1) / f64::from(src.1));
    let (w, h) = scaled(src, s, dst);
    (s, ((dst.0 - w) / 2, (dst.1 - h) / 2))
}

fn scaled(src: (u32, u32), s: f64, dst: (u32, u32)) -> (u32, u32) {
    let side = |v: u32, max: u32| ((f64::from(v) * s).round() as u32).min(max);
    (side(src.0, dst.0), side(src.1, dst.1))
}

/// Clamps a region to an item of `size` and rounds its sides down to even (encoders need even
/// sides). `None` when less than 2 x 2 pixels are left.
pub fn clamp_crop(crop: PixelRect, size: (u32, u32)) -> Option<PixelRect> {
    let (x, y) = (crop.x.min(size.0), crop.y.min(size.1));
    let w = crop.w.min(size.0 - x) & !1;
    let h = crop.h.min(size.1 - y) & !1;
    (w >= 2 && h >= 2).then_some(PixelRect { x, y, w, h })
}

/// Nearest-neighbour scales top-down BGRA `src` into a black `dst`-sized frame, fitted by [`fit`].
pub fn letterbox(src: &[u8], src_size: (u32, u32), dst: (u32, u32)) -> Vec<u8> {
    let mut out = vec![0u8; dst.0 as usize * dst.1 as usize * 4];
    let (s, (ox, oy)) = fit(src_size, dst);
    let (w, h) = scaled(src_size, s, dst);
    if src.len() < src_size.0 as usize * src_size.1 as usize * 4 || s <= 0.0 {
        return out;
    }
    for y in 0..h {
        let sy = ((f64::from(y) / s) as u32).min(src_size.1 - 1) as usize;
        for x in 0..w {
            let sx = ((f64::from(x) / s) as u32).min(src_size.0 - 1) as usize;
            let from = (sy * src_size.0 as usize + sx) * 4;
            let to = ((oy + y) as usize * dst.0 as usize + (ox + x) as usize) * 4;
            out[to..to + 4].copy_from_slice(&src[from..from + 4]);
        }
    }
    out
}

#[cfg(windows)]
pub use imp::FrameSource;

#[cfg(windows)]
mod imp {
    use std::sync::Arc;
    use std::sync::atomic::{AtomicBool, Ordering};
    use std::sync::mpsc::{SyncSender, TrySendError, sync_channel};
    use std::thread::JoinHandle;
    use std::time::Duration;

    use windows::Foundation::TypedEventHandler;
    use windows::Graphics::Capture::{
        Direct3D11CaptureFramePool, GraphicsCaptureItem, GraphicsCaptureSession,
    };
    use windows::Graphics::DirectX::Direct3D11::IDirect3DDevice;
    use windows::Graphics::DirectX::DirectXPixelFormat;
    use windows::Graphics::SizeInt32;
    use windows::Win32::Foundation::{HMODULE, HWND, POINT};
    use windows::Win32::Graphics::Direct3D::D3D_DRIVER_TYPE_HARDWARE;
    use windows::Win32::Graphics::Direct3D11::{
        D3D11_BOX, D3D11_CPU_ACCESS_READ, D3D11_CREATE_DEVICE_BGRA_SUPPORT, D3D11_MAP_READ,
        D3D11_MAPPED_SUBRESOURCE, D3D11_SDK_VERSION, D3D11_TEXTURE2D_DESC, D3D11_USAGE_STAGING,
        D3D11CreateDevice, ID3D11Device, ID3D11DeviceContext, ID3D11Texture2D,
    };
    use windows::Win32::Graphics::Dxgi::Common::{DXGI_FORMAT_B8G8R8A8_UNORM, DXGI_SAMPLE_DESC};
    use windows::Win32::Graphics::Dxgi::{IDXGIAdapter, IDXGIDevice};
    use windows::Win32::Graphics::Gdi::{MONITOR_DEFAULTTOPRIMARY, MonitorFromPoint};
    use windows::Win32::System::WinRT::Direct3D11::{
        CreateDirect3D11DeviceFromDXGIDevice, IDirect3DDxgiInterfaceAccess,
    };
    use windows::Win32::System::WinRT::Graphics::Capture::IGraphicsCaptureItemInterop;
    use windows::Win32::System::WinRT::{RO_INIT_MULTITHREADED, RoInitialize};
    use windows::core::{IInspectable, Interface};

    use super::{FPS, clamp_crop, frame_index, letterbox};
    use crate::error::RecordError;
    use crate::geometry::PixelRect;
    use crate::record::mixer::HNS;
    use crate::record::types::Area;
    use crate::record::{Frame, Msg, now_hns};

    const PIXELS: DirectXPixelFormat = DirectXPixelFormat::B8G8R8A8UIntNormalized;

    fn wgc(e: windows::core::Error) -> RecordError {
        RecordError::Encoder(e.message())
    }

    /// A running video capture. Dropping it stops the capture and joins its thread.
    pub struct FrameSource {
        stop: Arc<AtomicBool>,
        thread: Option<JoinHandle<()>>,
        size: (u32, u32),
    }

    impl FrameSource {
        /// Starts capturing `area` (on the monitor at `monitor_origin` for a rectangle or the
        /// screen) at [`FPS`], sending [`Msg::Video`] frames stamped against `base_hns` (a
        /// [`now_hns`] reading) to `tx`. A closed window or lost screen sends
        /// [`Msg::Lost`] and ends the stream.
        pub fn start(
            area: Area,
            monitor_origin: (i32, i32),
            base_hns: i64,
            tx: SyncSender<Msg>,
        ) -> Result<Self, RecordError> {
            let stop = Arc::new(AtomicBool::new(false));
            let (ready_tx, ready_rx) = sync_channel(1);
            let flag = Arc::clone(&stop);
            let thread = std::thread::Builder::new()
                .name("record-video".into())
                .spawn(move || run(area, monitor_origin, base_hns, &tx, &flag, &ready_tx))
                .map_err(|e| RecordError::Encoder(e.to_string()))?;
            let size = ready_rx
                .recv()
                .map_err(|_| RecordError::Encoder("the capture thread ended".into()))??;
            Ok(Self {
                stop,
                thread: Some(thread),
                size,
            })
        }

        /// Size of every frame, in pixels (both sides even).
        pub fn size(&self) -> (u32, u32) {
            self.size
        }
    }

    impl Drop for FrameSource {
        fn drop(&mut self) {
            self.stop.store(true, Ordering::Relaxed);
            if let Some(t) = self.thread.take() {
                let _ = t.join();
            }
        }
    }

    fn run(
        area: Area,
        origin: (i32, i32),
        base: i64,
        tx: &SyncSender<Msg>,
        stop: &AtomicBool,
        ready: &SyncSender<Result<(u32, u32), RecordError>>,
    ) {
        // SAFETY: apartment init for this thread; an error means it is already initialised.
        let _ = unsafe { RoInitialize(RO_INIT_MULTITHREADED) };
        let mut cap = match Capture::open(area, origin) {
            Ok(c) => c,
            Err(e) => {
                let _ = ready.send(Err(e));
                return;
            }
        };
        let _ = ready.send(Ok(cap.out));
        let period = HNS / i64::from(FPS);
        let mut slot = frame_index(now_hns() - base, FPS);
        let mut latest: Option<Vec<u8>> = None;
        while !stop.load(Ordering::Relaxed) {
            if cap.closed.load(Ordering::Relaxed) {
                let _ = tx.send(Msg::Lost(RecordError::Stopped));
                break;
            }
            match cap.grab() {
                Ok(Some(px)) => latest = Some(px),
                Ok(None) => {}
                Err(e) => {
                    let _ = tx.send(Msg::Lost(e));
                    break;
                }
            }
            if let Some(px) = &latest {
                let frame = Frame {
                    ts_hns: slot * period,
                    bgra: px.clone(),
                };
                // A full queue drops the frame (the writer is behind); a closed one ends us.
                if let Err(TrySendError::Disconnected(_)) = tx.try_send(Msg::Video(frame)) {
                    break;
                }
            }
            slot += 1;
            let now = now_hns() - base;
            let due = slot * period;
            if due > now {
                std::thread::sleep(Duration::from_nanos(((due - now) * 100) as u64));
            } else {
                slot = slot.max(frame_index(now, FPS));
            }
        }
        cap.close();
    }

    struct Capture {
        device: ID3D11Device,
        ctx: ID3D11DeviceContext,
        d3d: IDirect3DDevice,
        pool: Direct3D11CaptureFramePool,
        session: GraphicsCaptureSession,
        pool_size: SizeInt32,
        crop: Option<PixelRect>,
        out: (u32, u32),
        staging: Option<(ID3D11Texture2D, (u32, u32))>,
        closed: Arc<AtomicBool>,
        // Kept alive for the session's lifetime.
        _item: GraphicsCaptureItem,
    }

    impl Capture {
        fn open(area: Area, origin: (i32, i32)) -> Result<Self, RecordError> {
            if !GraphicsCaptureSession::IsSupported().unwrap_or(false) {
                return Err(RecordError::NoCaptureSupport);
            }
            let interop =
                windows::core::factory::<GraphicsCaptureItem, IGraphicsCaptureItemInterop>()
                    .map_err(wgc)?;
            // SAFETY: the HWND and HMONITOR are plain handle values; the interop validates them
            // and fails for a handle that is gone.
            let item: GraphicsCaptureItem = unsafe {
                match area {
                    Area::Window(h) => interop.CreateForWindow(HWND(h as *mut _)),
                    _ => {
                        let pt = POINT {
                            x: origin.0,
                            y: origin.1,
                        };
                        interop.CreateForMonitor(MonitorFromPoint(pt, MONITOR_DEFAULTTOPRIMARY))
                    }
                }
            }
            .map_err(|_| RecordError::Stopped)?;
            let size = item.Size().map_err(wgc)?;
            let item_size = (size.Width.max(0) as u32, size.Height.max(0) as u32);
            let crop = match area {
                Area::Rect(r) => Some(clamp_crop(r, item_size).ok_or_else(|| {
                    RecordError::Encoder("the chosen area is outside the screen".into())
                })?),
                _ => None,
            };
            let out = crop.map_or(
                ((item_size.0 & !1).max(2), (item_size.1 & !1).max(2)),
                |c| (c.w, c.h),
            );

            let mut device = None;
            let mut ctx = None;
            // SAFETY: out-pointers to locals that live across the call.
            unsafe {
                D3D11CreateDevice(
                    None::<&IDXGIAdapter>,
                    D3D_DRIVER_TYPE_HARDWARE,
                    HMODULE::default(),
                    D3D11_CREATE_DEVICE_BGRA_SUPPORT,
                    None,
                    D3D11_SDK_VERSION,
                    Some(&mut device),
                    None,
                    Some(&mut ctx),
                )
            }
            .map_err(wgc)?;
            let (Some(device), Some(ctx)) = (device, ctx) else {
                return Err(RecordError::Encoder("no Direct3D 11 device".into()));
            };
            let dxgi: IDXGIDevice = device.cast().map_err(wgc)?;
            // SAFETY: `dxgi` is a valid DXGI device for the call.
            let d3d: IDirect3DDevice = unsafe { CreateDirect3D11DeviceFromDXGIDevice(&dxgi) }
                .and_then(|i: IInspectable| i.cast())
                .map_err(wgc)?;
            let pool = Direct3D11CaptureFramePool::CreateFreeThreaded(&d3d, PIXELS, 2, size)
                .map_err(wgc)?;
            let session = pool.CreateCaptureSession(&item).map_err(wgc)?;
            // Windows 11 can hide the yellow capture border; Windows 10 cannot (no such property).
            let _ = session.SetIsBorderRequired(false);
            let closed = Arc::new(AtomicBool::new(false));
            let flag = Arc::clone(&closed);
            item.Closed(
                &TypedEventHandler::<GraphicsCaptureItem, IInspectable>::new(move |_, _| {
                    flag.store(true, Ordering::Relaxed);
                    Ok(())
                }),
            )
            .map_err(wgc)?;
            session.StartCapture().map_err(wgc)?;
            Ok(Self {
                device,
                ctx,
                d3d,
                pool,
                session,
                pool_size: size,
                crop,
                out,
                staging: None,
                closed,
                _item: item,
            })
        }

        /// The newest frame since the last call as top-down BGRA of `out` size, or `None` when
        /// nothing changed.
        fn grab(&mut self) -> Result<Option<Vec<u8>>, RecordError> {
            let mut newest = None;
            while let Ok(f) = self.pool.TryGetNextFrame() {
                newest = Some(f);
            }
            let Some(frame) = newest else {
                return Ok(None);
            };
            let content = frame.ContentSize().map_err(wgc)?;
            if content != self.pool_size && content.Width > 0 && content.Height > 0 {
                self.pool
                    .Recreate(&self.d3d, PIXELS, 2, content)
                    .map_err(wgc)?;
                self.pool_size = content;
            }
            let access: IDirect3DDxgiInterfaceAccess =
                frame.Surface().and_then(|s| s.cast()).map_err(wgc)?;
            // SAFETY: `access` wraps a live Direct3D surface; GetInterface returns an AddRef'd
            // texture, and GetDesc writes into a local.
            let tex: ID3D11Texture2D = unsafe { access.GetInterface() }.map_err(wgc)?;
            let mut desc = D3D11_TEXTURE2D_DESC::default();
            // SAFETY: as above.
            unsafe { tex.GetDesc(&mut desc) };
            let avail = (
                (content.Width.max(0) as u32).min(desc.Width),
                (content.Height.max(0) as u32).min(desc.Height),
            );
            let region = match self.crop {
                Some(c) => clamp_crop(c, avail).ok_or(RecordError::Stopped)?,
                None => {
                    // An odd monitor side is trimmed by one pixel instead of rescaled.
                    let trim = |a: u32, o: u32| if a == o + 1 { o } else { a };
                    PixelRect {
                        x: 0,
                        y: 0,
                        w: trim(avail.0, self.out.0),
                        h: trim(avail.1, self.out.1),
                    }
                }
            };
            if region.w == 0 || region.h == 0 {
                return Ok(None);
            }
            let px = self.read(&tex, region)?;
            let size = (region.w, region.h);
            Ok(Some(if size == self.out {
                px
            } else {
                letterbox(&px, size, self.out)
            }))
        }

        /// Copies `region` of `tex` to the CPU as tightly packed BGRA.
        fn read(
            &mut self,
            tex: &ID3D11Texture2D,
            region: PixelRect,
        ) -> Result<Vec<u8>, RecordError> {
            let size = (region.w, region.h);
            let staging = match &self.staging {
                Some((t, s)) if *s == size => t.clone(),
                _ => {
                    let t = self.make_staging(size)?;
                    self.staging = Some((t.clone(), size));
                    t
                }
            };
            let bx = D3D11_BOX {
                left: region.x,
                top: region.y,
                front: 0,
                right: region.x + region.w,
                bottom: region.y + region.h,
                back: 1,
            };
            let row = region.w as usize * 4;
            let mut px = vec![0u8; row * region.h as usize];
            // SAFETY: the box lies inside `tex` (clamped to its size), the staging texture has the
            // box's size, and while it is mapped each of the `h` rows read is `row` bytes inside
            // its `RowPitch`-strided memory.
            unsafe {
                self.ctx
                    .CopySubresourceRegion(&staging, 0, 0, 0, 0, tex, 0, Some(&raw const bx));
                let mut map = D3D11_MAPPED_SUBRESOURCE::default();
                self.ctx
                    .Map(&staging, 0, D3D11_MAP_READ, 0, Some(&mut map))
                    .map_err(wgc)?;
                let src = map.pData as *const u8;
                for (y, dst) in px.chunks_exact_mut(row).enumerate() {
                    let from = src.add(y * map.RowPitch as usize);
                    std::ptr::copy_nonoverlapping(from, dst.as_mut_ptr(), row);
                }
                self.ctx.Unmap(&staging, 0);
            }
            Ok(px)
        }

        fn make_staging(&self, (w, h): (u32, u32)) -> Result<ID3D11Texture2D, RecordError> {
            let desc = D3D11_TEXTURE2D_DESC {
                Width: w,
                Height: h,
                MipLevels: 1,
                ArraySize: 1,
                Format: DXGI_FORMAT_B8G8R8A8_UNORM,
                SampleDesc: DXGI_SAMPLE_DESC {
                    Count: 1,
                    Quality: 0,
                },
                Usage: D3D11_USAGE_STAGING,
                BindFlags: 0,
                CPUAccessFlags: D3D11_CPU_ACCESS_READ.0 as u32,
                MiscFlags: 0,
            };
            let mut t = None;
            // SAFETY: `desc` and the out-pointer are locals that outlive the call.
            unsafe { self.device.CreateTexture2D(&desc, None, Some(&mut t)) }.map_err(wgc)?;
            t.ok_or_else(|| RecordError::Encoder("no staging texture".into()))
        }

        fn close(&self) {
            let _ = self.session.Close();
            let _ = self.pool.Close();
        }
    }
}

#[cfg(test)]
mod tests {
    use super::*;

    fn px(x: u32, y: u32, w: u32, h: u32) -> PixelRect {
        PixelRect { x, y, w, h }
    }

    #[test]
    fn frame_index_slots() {
        assert_eq!(frame_index(0, 30), 0);
        assert_eq!(frame_index(HNS, 30), 30);
        assert_eq!(frame_index(HNS / 30 - 1, 30), 0);
        assert_eq!(frame_index(-5, 30), 0);
    }

    #[test]
    fn fit_letterboxes_and_pillarboxes() {
        assert_eq!(fit((100, 50), (200, 200)), (2.0, (0, 50)));
        assert_eq!(fit((50, 100), (200, 200)), (2.0, (50, 0)));
        assert_eq!(fit((400, 400), (200, 100)), (0.25, (50, 0)));
        assert_eq!(fit((0, 10), (20, 20)), (1.0, (0, 0)));
    }

    #[test]
    fn crop_clamps_to_item_and_evens() {
        assert_eq!(
            clamp_crop(px(10, 10, 101, 51), (1920, 1080)),
            Some(px(10, 10, 100, 50))
        );
        assert_eq!(
            clamp_crop(px(1900, 1000, 100, 100), (1920, 1080)),
            Some(px(1900, 1000, 20, 80))
        );
        assert_eq!(clamp_crop(px(1919, 0, 50, 50), (1920, 1080)), None);
        assert_eq!(clamp_crop(px(5000, 0, 50, 50), (1920, 1080)), None);
    }

    #[test]
    fn letterbox_scales_into_black() {
        // 2x1 white-ish source into 4x4: 4x2 picture centred vertically.
        let src = [9u8; 2 * 4];
        let out = letterbox(&src, (2, 1), (4, 4));
        assert_eq!(out.len(), 4 * 4 * 4);
        let row = |y: usize| &out[y * 16..(y + 1) * 16];
        assert!(row(0).iter().all(|b| *b == 0));
        assert!(row(1).iter().all(|b| *b == 9));
        assert!(row(2).iter().all(|b| *b == 9));
        assert!(row(3).iter().all(|b| *b == 0));
    }

    /// Device check: `cargo test -p snip -- --ignored capture_smoke`.
    #[cfg(windows)]
    #[test]
    #[ignore = "needs a desktop session with Graphics Capture"]
    fn capture_smoke() {
        use crate::record::{Area, Msg, now_hns};
        let (tx, rx) = std::sync::mpsc::sync_channel(256);
        let src = FrameSource::start(Area::Screen, (0, 0), now_hns(), tx).unwrap();
        std::thread::sleep(std::time::Duration::from_secs(1));
        drop(src);
        let frames = rx.try_iter().filter(|m| matches!(m, Msg::Video(_))).count();
        assert!((20..=40).contains(&frames), "{frames} frames");
    }
}
