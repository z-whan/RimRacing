# Translation updates / 翻译更新

Start with [the English base files](../Languages/English/Keyed) for a new translation. For an existing pack, apply each release in order. Merge **Added** keys, review **Changed** against **Previous**, and drop **Removed** keys. Keep placeholders, formatting and escape sequences intact. Each XML file groups entries by their original filename.

新建翻译请使用英文基础文件。维护旧版时按版本合并新增键，对照 Previous 检查改写，移除已删除键。保留占位符、格式和转义。首版取自公开发行包。

Version | Added | Changed | Removed | Total
---|---:|---:|---:|---:
[v0.1.0](v0.1.0/) | 1099 | 0 | 0 | 1099
[v0.2.0](v0.2.0/) | 244 | 42 | 0 | 1343
[v0.3.0](v0.3.0/) | 241 | 17 | 5 | 1579
[v0.3.1](v0.3.1/) | 14 | 8 | 0 | 1593
[v0.4.0](v0.4.0/) | 163 | 1 | 0 | 1756

### v0.4.0 translation notes / 翻译提示

If your base is v0.3.1, apply [Added](v0.4.0/Added.xml) and [Changed](v0.4.0/Changed.xml) once. [Previous](v0.4.0/Previous.xml) is for comparison only. The total includes 1,749 base keys and 7 optional IsoRim camera keys. Keep the RR3D_ keys in a separate Onboard.xml for the optional module. RR_AnaPedals now displays km/h. Keep all three format specifiers unchanged.

从 v0.3.1 更新时，合并 Added 和 Changed 各一次。Previous 仅供对照。总数包括 1,749 个基础键和 7 个可选的 IsoRim 车载镜头键。请将 RR3D_ 开头的键单独放在可选模块的 Onboard.xml 中。RR_AnaPedals 已改用 km/h，请保留三个占位符及其格式。

### v0.1.0 duplicate key

The original release used RR_FraDeclined twice. The baseline lists the longer Career.xml text. Authority.xml also used the same key for “Declined”. Later versions separate the two messages.
