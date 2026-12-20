# Translation updates / 翻译更新

Start with [all current English strings](../Languages/English/Keyed) for a new translation. For an existing pack, apply each release in order. Merge **Added** keys, review **Changed** against **Previous**, and drop **Removed** keys. Keep placeholders, formatting and escape sequences intact. Each XML file groups entries by their original filename.

新建翻译请使用完整英文库。维护旧版时按版本合并新增键，对照 Previous 检查改写，移除已删除键。保留占位符、格式和转义。首版取自公开发行包。

Version | Added | Changed | Removed | Total
---|---:|---:|---:|---:
[v0.1.0](v0.1.0/) | 1099 | 0 | 0 | 1099
[v0.2.0](v0.2.0/) | 244 | 42 | 0 | 1343
[v0.3.0](v0.3.0/) | 241 | 17 | 5 | 1579
[v0.3.1](v0.3.1/) | 14 | 8 | 0 | 1593

### v0.1.0 duplicate key

The original release used RR_FraDeclined twice. The baseline lists the longer Career.xml text. Authority.xml also used the same key for “Declined”. Later versions separate the two messages.
