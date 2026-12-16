//! Local-server model lists against wiremock servers.

use providers::{NoKeys, OpenAiCompat, Provider, ProviderConfig, Wire};
use std::sync::Arc;
use wiremock::matchers::{body_partial_json, method, path};
use wiremock::{Mock, MockServer, ResponseTemplate};

fn client(server: &MockServer, id: &str) -> OpenAiCompat {
    let cfg = ProviderConfig {
        id: id.into(),
        wire: Wire::OpenAi,
        base_url: format!("{}/v1", server.uri()).parse().unwrap(),
        model: String::new(),
        key_host: None,
        supports_effort: false,
    };
    OpenAiCompat::new(cfg, Arc::new(NoKeys)).unwrap()
}

async fn show(s: &MockServer, name: &str, t: ResponseTemplate) {
    Mock::given(method("POST"))
        .and(path("/api/show"))
        .and(body_partial_json(serde_json::json!({ "model": name })))
        .respond_with(t)
        .mount(s)
        .await;
}

#[tokio::test]
async fn ollama_reads_capabilities_and_survives_a_failing_show() {
    let s = MockServer::start().await;
    Mock::given(method("GET"))
        .and(path("/api/tags"))
        .respond_with(ResponseTemplate::new(200).set_body_string(
            r#"{"models":[{"name":"llava"},{"name":"text"},{"name":"broken"},{"name":"embed"}]}"#,
        ))
        .mount(&s)
        .await;
    let json = |b: &str| ResponseTemplate::new(200).set_body_string(b.to_owned());
    show(
        &s,
        "llava",
        json(r#"{"capabilities":["completion","vision"]}"#),
    )
    .await;
    show(&s, "text", json(r#"{"capabilities":["completion"]}"#)).await;
    show(&s, "broken", ResponseTemplate::new(500)).await;
    show(&s, "embed", json(r#"{"capabilities":["embedding"]}"#)).await;
    let got = client(&s, "ollama").fetch_models().await.unwrap();
    let view: Vec<_> = got.iter().map(|m| (m.id.as_str(), m.image)).collect();
    assert_eq!(
        view,
        [
            ("llava", Some(true)),
            ("text", Some(false)),
            ("broken", None)
        ]
    );
    // N + 1 requests for N models.
    assert_eq!(s.received_requests().await.unwrap().len(), 5);
}

#[tokio::test]
async fn ollama_empty_list_is_empty_not_error() {
    let s = MockServer::start().await;
    Mock::given(method("GET"))
        .and(path("/api/tags"))
        .respond_with(ResponseTemplate::new(200).set_body_string(r#"{"models":[]}"#))
        .mount(&s)
        .await;
    assert!(
        client(&s, "ollama")
            .fetch_models()
            .await
            .unwrap()
            .is_empty()
    );
}

#[tokio::test]
async fn lmstudio_lists_from_the_rest_path() {
    let s = MockServer::start().await;
    Mock::given(method("GET"))
        .and(path("/api/v1/models"))
        .respond_with(ResponseTemplate::new(200).set_body_string(
            r#"{"models":[{"type":"llm","key":"q","capabilities":{"vision":true}},
            {"type":"embedding","key":"e"}]}"#,
        ))
        .mount(&s)
        .await;
    let got = client(&s, "lmstudio").fetch_models().await.unwrap();
    assert_eq!(got.len(), 1);
    assert_eq!((got[0].id.as_str(), got[0].image), ("q", Some(true)));
}

#[tokio::test]
async fn llamacpp_reads_modalities_from_v1_models() {
    let s = MockServer::start().await;
    Mock::given(method("GET"))
        .and(path("/v1/models"))
        .respond_with(ResponseTemplate::new(200).set_body_string(
            r#"{"data":[{"id":"m.gguf","architecture":{"input_modalities":["text","image"]}}]}"#,
        ))
        .mount(&s)
        .await;
    let got = client(&s, "llamacpp").fetch_models().await.unwrap();
    assert_eq!(got[0].image, Some(true));
}
