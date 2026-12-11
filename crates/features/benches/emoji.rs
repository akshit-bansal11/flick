//! Query latency for emoji and symbols over the real data (budget 0.5 ms).

use criterion::{Criterion, criterion_group, criterion_main};
use features::{Feature, FeatureCtx, TaskScope, emoji::Emoji};
use launcher_core::{Config, Input, Mode, store::Store};
use std::hint::black_box;
use std::sync::Arc;

struct Sink;
impl features::EventSink for Sink {
    fn emit(&self, _: &str, _: serde_json::Value) {}
}

fn input(t: &str) -> Input {
    Input {
        raw: t.into(),
        text: t.into(),
        mode: Mode::Emoji,
        seq: 1,
    }
}

fn bench(c: &mut Criterion) {
    let ctx = FeatureCtx {
        config: Arc::new(arc_swap::ArcSwap::from_pointee(Config::default())),
        store: Arc::new(Store::open_in_memory().expect("in-memory store")),
        providers: Arc::new(arc_swap::ArcSwap::from_pointee(
            providers::hub::ProviderHub::new(vec![]),
        )),
        http: reqwest::Client::new(),
        events: Arc::new(Sink),
        tasks: TaskScope::new(),
    };
    let f = Emoji::default();
    f.start(ctx).expect("start");
    for (name, text) in [
        ("smile", "smile"),
        ("arrow", "arrow"),
        ("alt 169", "alt 169"),
        ("empty", ""),
        ("no match", "qqqzzz"),
    ] {
        let i = input(text);
        c.bench_function(&format!("emoji query {name}"), |b| {
            b.iter(|| f.query(black_box(&i)))
        });
    }
}

criterion_group!(benches, bench);
criterion_main!(benches);
