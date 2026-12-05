//! Query latency for the developer utilities (budget 0.5 ms).

use criterion::{Criterion, criterion_group, criterion_main};
use features::{Feature, devutils::DevUtils};
use launcher_core::{Input, Mode};
use std::hint::black_box;

fn input(t: &str) -> Input {
    Input {
        raw: t.into(),
        text: t.into(),
        mode: Mode::Calc,
        seq: 1,
    }
}

fn bench(c: &mut Criterion) {
    let item = r#"{"id":12345,"name":"flick","tags":["a","b","c"],"nested":{"ok":true,"n":null,"x":1.5}},"#;
    let json = format!("json [{}{{}}]", item.repeat(2048 / item.len() + 1));
    let cases = [
        ("json 2KB", json),
        ("uuid v7", "uuid v7".to_string()),
        ("password 64", "password 64".to_string()),
        ("sha256", "sha256 hello world".to_string()),
        ("ts", "ts 1700000000".to_string()),
        ("no match", "notepad".to_string()),
    ];
    for (name, text) in cases {
        let i = input(&text);
        c.bench_function(&format!("devutils query {name}"), |b| {
            b.iter(|| DevUtils.query(black_box(&i)))
        });
    }
}

criterion_group!(benches, bench);
criterion_main!(benches);
