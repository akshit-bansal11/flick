//! Selection geometry with no UI types. The overlay works in CSS (logical) pixels; capture is physical.

/// Smallest selection side, in physical pixels, that counts as a selection.
const MIN_SIDE: u32 = 4;

/// A rectangle in CSS/logical pixels.
#[derive(Clone, Copy, Debug, PartialEq)]
pub struct Rect {
    /// Left edge.
    pub x: f64,
    /// Top edge.
    pub y: f64,
    /// Width.
    pub w: f64,
    /// Height.
    pub h: f64,
}

/// A rectangle in physical image pixels.
#[derive(Clone, Copy, Debug, PartialEq, Eq)]
pub struct PixelRect {
    /// Left edge.
    pub x: u32,
    /// Top edge.
    pub y: u32,
    /// Width.
    pub w: u32,
    /// Height.
    pub h: u32,
}

/// Maps `sel` (logical px, relative to the captured monitor's top-left) to a pixel rectangle of an
/// image of `image_size` pixels, clamped to the image. `None` when `scale` is invalid or either
/// side is under 4 px.
pub fn selection_to_pixels(sel: Rect, scale: f64, image_size: (u32, u32)) -> Option<PixelRect> {
    if !scale.is_finite() || scale <= 0.0 {
        return None;
    }
    let (iw, ih) = (f64::from(image_size.0), f64::from(image_size.1));
    let edge = |v: f64, max: f64| (v * scale).round().clamp(0.0, max);
    let (xa, xb) = (edge(sel.x, iw), edge(sel.x + sel.w, iw));
    let (ya, yb) = (edge(sel.y, ih), edge(sel.y + sel.h, ih));
    let (x0, x1) = (xa.min(xb), xa.max(xb));
    let (y0, y1) = (ya.min(yb), ya.max(yb));
    let (w, h) = ((x1 - x0) as u32, (y1 - y0) as u32);
    (w >= MIN_SIDE && h >= MIN_SIDE).then_some(PixelRect {
        x: x0 as u32,
        y: y0 as u32,
        w,
        h,
    })
}

/// Where the result card's top-left goes: below the selection if it fits on the monitor, else
/// above, clamped to the monitor. `gap` separates card and selection.
pub fn result_position(sel: Rect, card: (f64, f64), monitor: Rect, gap: f64) -> (f64, f64) {
    let x = sel.x.min(monitor.x + monitor.w - card.0).max(monitor.x);
    let below = sel.y + sel.h + gap;
    let y = if below + card.1 <= monitor.y + monitor.h {
        below
    } else {
        (sel.y - card.1 - gap).max(monitor.y)
    };
    (x, y)
}

#[cfg(test)]
mod tests {
    use super::*;

    fn rect(x: f64, y: f64, w: f64, h: f64) -> Rect {
        Rect { x, y, w, h }
    }

    fn px(x: u32, y: u32, w: u32, h: u32) -> PixelRect {
        PixelRect { x, y, w, h }
    }

    #[test]
    fn pixels_identity_at_scale_one() {
        assert_eq!(
            selection_to_pixels(rect(10.0, 20.0, 100.0, 50.0), 1.0, (1000, 500)),
            Some(px(10, 20, 100, 50))
        );
    }

    #[test]
    fn pixels_scale_with_dpi() {
        assert_eq!(
            selection_to_pixels(rect(10.0, 20.0, 100.0, 50.0), 2.0, (2000, 1000)),
            Some(px(20, 40, 200, 100))
        );
    }

    #[test]
    fn pixels_clamped_to_image() {
        assert_eq!(
            selection_to_pixels(rect(-20.0, 50.0, 320.0, 350.0), 1.0, (100, 100)),
            Some(px(0, 50, 100, 50))
        );
    }

    #[test]
    fn pixels_too_small_is_none() {
        assert_eq!(
            selection_to_pixels(rect(10.0, 10.0, 3.0, 80.0), 1.0, (100, 100)),
            None
        );
        assert_eq!(
            selection_to_pixels(rect(10.0, 10.0, 80.0, 3.0), 1.0, (100, 100)),
            None
        );
    }

    #[test]
    fn pixels_fractional_scale_rounds_edges() {
        assert_eq!(
            selection_to_pixels(rect(10.0, 10.0, 40.0, 40.0), 1.5, (300, 300)),
            Some(px(15, 15, 60, 60))
        );
    }

    #[test]
    fn pixels_bad_scale_is_none() {
        for scale in [0.0, -1.0, f64::NAN, f64::INFINITY] {
            assert_eq!(
                selection_to_pixels(rect(0.0, 0.0, 50.0, 50.0), scale, (100, 100)),
                None
            );
        }
    }

    #[test]
    fn pixels_dragged_backwards_still_counts() {
        assert_eq!(
            selection_to_pixels(rect(110.0, 70.0, -100.0, -50.0), 1.0, (1000, 500)),
            Some(px(10, 20, 100, 50))
        );
    }

    #[test]
    fn position_below_when_it_fits() {
        let monitor = rect(0.0, 0.0, 1920.0, 1080.0);
        let p = result_position(
            rect(100.0, 100.0, 200.0, 100.0),
            (440.0, 220.0),
            monitor,
            8.0,
        );
        assert_eq!(p, (100.0, 208.0));
    }

    #[test]
    fn position_above_when_below_does_not_fit() {
        let monitor = rect(0.0, 0.0, 1920.0, 1080.0);
        let p = result_position(
            rect(100.0, 900.0, 200.0, 100.0),
            (440.0, 220.0),
            monitor,
            8.0,
        );
        assert_eq!(p, (100.0, 672.0));
    }

    #[test]
    fn position_clamped_at_right_edge_and_top() {
        let monitor = rect(0.0, 0.0, 1920.0, 1080.0);
        let p = result_position(
            rect(1800.0, 10.0, 100.0, 1060.0),
            (440.0, 220.0),
            monitor,
            8.0,
        );
        assert_eq!(p, (1480.0, 0.0));
    }
}
