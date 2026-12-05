//! The emoji and symbol index: parsed once from the two vendored TSV files, searched by
//! word. Pure; no I/O.

/// One emoji or symbol.
pub(crate) struct Row {
    /// Hyphen-joined hex code points as in the data (the id suffix).
    pub hex: String,
    /// The character(s) built from `hex`.
    pub glyph: String,
    /// Lower-case name.
    pub name: String,
    /// Lower-case keywords.
    pub keywords: String,
    /// Index into `Index::groups`.
    group: usize,
    /// Alt code as shown (`Alt+0169`), empty when none.
    pub alt: String,
}

/// All rows, plus how many data lines were skipped as unreadable.
pub(crate) struct Index {
    pub rows: Vec<Row>,
    groups: Vec<String>,
    /// Lines skipped: too few columns or an invalid code point.
    pub skipped: usize,
}

/// Glyph for hyphen-joined hex code points, `None` when any part is not a valid scalar.
fn glyph(hex: &str) -> Option<String> {
    hex.split('-')
        .map(|p| u32::from_str_radix(p, 16).ok().and_then(char::from_u32))
        .collect()
}

impl Index {
    /// Parses TSV text (`hex name keywords group altcode ...`). Rows that cannot be read are
    /// counted in `skipped`, never an error.
    pub fn parse(sources: &[&str]) -> Index {
        let mut idx = Index {
            rows: Vec::new(),
            groups: Vec::new(),
            skipped: 0,
        };
        for line in sources.iter().flat_map(|s| s.lines()) {
            if line.trim().is_empty() {
                continue;
            }
            let c: Vec<&str> = line.split('\t').collect();
            let glyph = c.first().and_then(|h| glyph(h));
            let (Some(glyph), true) = (glyph, c.len() >= 4) else {
                idx.skipped += 1;
                continue;
            };
            let group = match idx.groups.iter().position(|g| g == c[3]) {
                Some(i) => i,
                None => {
                    idx.groups.push(c[3].to_string());
                    idx.groups.len() - 1
                }
            };
            idx.rows.push(Row {
                hex: c[0].to_string(),
                glyph,
                name: c[1].to_ascii_lowercase(),
                keywords: c[2].to_ascii_lowercase(),
                group,
                alt: c.get(4).map(|a| a.to_string()).unwrap_or_default(),
            });
        }
        idx
    }

    /// Group label of a row, first letter upper-cased.
    pub fn group_label(&self, r: &Row) -> String {
        let g = &self.groups[r.group];
        let mut cs = g.chars();
        cs.next()
            .map(|f| f.to_uppercase().chain(cs).collect())
            .unwrap_or_default()
    }

    /// The first `n` rows of the smileys group.
    pub fn smileys(&self, n: usize) -> impl Iterator<Item = &Row> {
        let g = self.groups.iter().position(|g| g == "smileys & emotion");
        self.rows.iter().filter(move |r| Some(r.group) == g).take(n)
    }

    /// Row with this hex id.
    pub fn by_hex(&self, hex: &str) -> Option<&Row> {
        self.rows.iter().find(|r| r.hex == hex)
    }

    /// Rows whose Alt code is `code` (`169`) or its four-digit form (`0169`), four-digit first.
    pub fn by_alt(&self, code: &str) -> Vec<&Row> {
        let padded = format!("{code:0>4}");
        let mut hits: Vec<(u8, &Row)> = self
            .rows
            .iter()
            .filter_map(|r| {
                let digits = r.alt.strip_prefix("Alt+")?;
                if digits == padded {
                    Some((0, r))
                } else if digits == code {
                    Some((1, r))
                } else {
                    None
                }
            })
            .collect();
        hits.sort_by_key(|h| h.0);
        hits.into_iter().map(|h| h.1).collect()
    }

    /// Best `limit` rows for the words of `text`: every word must be a word prefix or a
    /// substring of the name or keywords. Exact name beats name prefix beats keyword.
    pub fn search(&self, text: &str, limit: usize) -> Vec<&Row> {
        let full = text.trim().to_ascii_lowercase();
        let words: Vec<&str> = full.split_whitespace().collect();
        if words.is_empty() {
            return Vec::new();
        }
        let mut hits: Vec<(u32, &Row)> = Vec::new();
        'rows: for r in &self.rows {
            let mut score = 0;
            for w in &words {
                score += if has_prefix(&r.name, w) {
                    4
                } else if has_prefix(&r.keywords, w) {
                    3
                } else if r.name.contains(w) {
                    2
                } else if r.keywords.contains(w) {
                    1
                } else {
                    continue 'rows;
                };
            }
            if r.name == full {
                score += 100;
            } else if r.name.starts_with(&full) {
                score += 50;
            }
            hits.push((score, r));
        }
        hits.sort_by(|a, b| b.0.cmp(&a.0).then(a.1.name.len().cmp(&b.1.name.len())));
        hits.into_iter().take(limit).map(|h| h.1).collect()
    }
}

fn has_prefix(hay: &str, word: &str) -> bool {
    hay.split(' ').any(|t| t.starts_with(word))
}
