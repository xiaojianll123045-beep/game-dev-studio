# 年度企业成立适用期来源

## 数据契约

- `SchemaVersion` 为 `1`。`Entries` 按目录 `EconomyId` 顺序记录适用窗口。`EconomyId` 是项目现有可经营经济体的正码。
- `EffectiveFrom` 包含当天，`EffectiveUntil` 排除当天。`null` 表示当前资料没有记录该游戏适用窗口的结束日。后续核对证实的制度中断可以结束窗口。同一经济体的窗口不得重叠。
- `1960-01-01` 是游戏基线。该值表示当地至少有一个早于基线、可支撑游戏企业成立的可证登记渠道。证据涉及一条联邦、省州或地方渠道时，不将其扩展解释成当地所有法域制度一致。
- 基线以后使用本表已核实的登记渠道或制度的保守适用起点。已知有更早制度但欠缺可用日期或适用范围时，不据此向前回填。本表控制经济体在游戏中的生成适用期，不表达法定主权、承认日期、边界归属或所有企业形态均可成立。
- 无条目指缺少本表采用的适用证据。目录成员、公司统计回填、人口数据、独立日期、立法提案、仅有颁布日期的材料都不能单独补齐登记窗口。

## 来源及取舍

| SourceId | 可证渠道与取舍 | 来源 |
| --- | --- | --- |
| `ARE-federal-companies` | 第 8/1984 号联邦商事公司法原预计 1984 年 7 月生效，后来延至 1985 年 1 月 1 日。采用该联邦渠道的实际生效日。 | [Arab Law Quarterly 法规沿革](https://brill.com/view/journals/alq/4/3/article-p216_5.xml) |
| `ARG-commercial-register` | 提交阿根廷国会的法典研究追溯 1859 年布宜诺斯艾利斯商法设立公共商业登记，并记载其 1862 年推广为全国商法。采用游戏基线。 | [阿根廷国会公开材料](https://ccycn.congreso.gob.ar/export/hcdn/comisiones/especiales/cbunificacioncodigos/ponencias/buenosaires/pdfs/117_Colegio_de_Abogados.pdf) |
| `AUS-queensland-register` | 昆士兰州档案索引列有 1957 和 1959 年注册的公司。采用游戏基线，并仅把它作为澳大利亚境内有可证登记渠道的依据。 | [昆士兰州档案公司登记索引](http://www.archives.qld.gov.au/downloads/Indexes/companies/Companies%201_A.pdf#page=15) |
| `BHS-companies-act` | 巴哈马成文公司法第 308 章首页列明 1992 年 8 月 1 日生效，政府在线目录另列 7 月 31 日。采用法规文本所载较晚日期。 | [巴哈马成文法规第 308 章](https://laws.bahamas.gov.bs/cms/images/LEGISLATION/PRINCIPAL/1992/1992-0018/1992-0018_2.pdf) |
| `BRA-bahia-register` | 巴伊亚州公共档案有 1851 年起的贸易法庭记录和 1876 年起的商事登记局记录，巴西参议院法律研究期刊解释了登记职能。采用游戏基线。 | [巴伊亚公共档案目录](https://www.ba.gov.br/fpc/sites/site-fpc/files/2025-10/Guia%20de%20Fundos%20APEB.pdf#page=8) · [巴西参议院法律研究期刊](https://www12.senado.leg.br/ril/edicoes/57/228/ril_v57_n228_p115.pdf) |
| `CAN-federal-letters-patent` | 加拿大最高法院追溯到 1869 年的联邦股份公司特许登记法。采用游戏基线，不把 1975 年加拿大商业公司法视为联邦渠道首次可用。 | [加拿大最高法院判决](https://www.canlii.org/fr/ca/csc/doc/1982/1982canlii55/1982canlii55.html) |
| `CHN-private-enterprise` | 1950 年《私营企业暂行条例》已规定新企业核准和设立后登记。采用游戏基线。后续工商及公司登记法规调整不作为该游戏适用窗口的首次起点。 | [广东省政府公报所载暂行条例](https://www.gd.gov.cn/zwgk/gongbao/1951/1/content/post_3352286.html) · [商务部公司登记条例](https://policy.mofcom.gov.cn/claw/clawContent.shtml?id=38524) |
| `DEU-commercial-register` | 德国商法典一般生效于 1900 年 1 月 1 日。柏林州档案另保存 1952 年起的东柏林企业登记记录。采用游戏基线，正码不指认分治期间所用法域。 | [德国联邦司法部商法典](https://www.gesetze-im-internet.de/hgb/HGB.pdf) · [柏林州档案](http://www.landesarchiv-berlin-viewer.de/crep304/) |
| `EGY-company-law` | 世界银行回顾 1954 年第 26 号法长期规管本国及外来投资者的公司设立。采用游戏基线。 | [世界银行历史报告](https://documents1.worldbank.org/curated/en/305441468271867414/txt/multi0page.txt) |
| `ESP-commercial-code` | 1885 年皇家法令规定商法自 1886 年元旦在半岛及邻近岛屿施行，含商业登记制度。采用游戏基线。 | [西班牙国家官方公报](https://www.boe.es/eli/es/rd/1885/08/22/(1)/con/) |
| `FRA-commercial-register` | 1919 年 3 月 18 日法律创设商事登记，1920 年 3 月 15 日已有施行规章。采用游戏基线。 | [WIPO 法律公报存档](https://www.wipo.int/edocs/pubdocs/fr/intproperty/120/wipo_pub_120_1919_04.pdf) · [施行规章](https://www.wipo.int/edocs/pubdocs/fr/intproperty/120/wipo_pub_120_1920_06.pdf) |
| `GBR-companies-house` | Companies House 的机构沿革和 1844 年原法记载注册制度，机构记录另载 1856 年已注册实例。采用游戏基线。 | [Companies House](https://companieshouse.blog.gov.uk/2018/07/03/what-is-companies-house/) · [英国官方立法库](https://www.legislation.gov.uk/ukpga/Vict/7-8/110/pdfs/ukpga_18440110_en.pdf) |
| `HKG-companies-registry` | 香港公司注册处确认 1865 年公司条例建制并设立注册处。采用游戏基线。 | [香港公司注册处沿革](https://www.cr.gov.hk/sc/publications/docs/studyreport-c.pdf) |
| `IDN-limited-companies` | 印尼审计署法规库把第 1/1995 号有限责任公司法的生效日期列为 1996 年 3 月 7 日。采用该已核实渠道的起点。 | [印尼审计署法规库](https://peraturan.bpk.go.id/Details/46102) |
| `IND-companies-act` | 1956 年公司法所附公报注记记载第 612 号命令确定 1956 年 4 月 1 日开始施行。采用游戏基线。 | [商务部收录的公司法文本及公报注记](http://images.policy.mofcom.gov.cn/flaw/201411/b665d001-fd4e-4561-86cd-c01602b4b75f.pdf) |
| `JPN-commercial-code` | 日本银行研究机构追溯 1890 年和 1899 年商法中的股份公司设立规则，日本法务局说明公司登记取得法人资格。采用游戏基线，1964 年商业登记法是后来的成文渠道。 | [日本银行金融研究所](https://www.imes.boj.or.jp/research/papers/english/me27-11.pdf) · [日本法务局](https://houmukyoku.moj.go.jp/gifu/page000024.pdf) |
| `KAZ-legal-entities` | 第 2198 号法第 19 条规定自公布日起施行，法律资料库记载《哈萨克斯坦真理报》于 1995 年 4 月 20 日公布。 | [Adilet 法规正文第 19 条](https://adilet.zan.kz/eng/docs/Z950002198_/compare) · [公布记录](https://prg.kz/banks/document/?doc_id=2003592) |
| `KEN-companies-act` | 肯尼亚法典第 486 章载公司法自 1962 年 1 月 1 日生效，适用公司设立。 | [Kenya Law](https://kenyalaw.org/kl/fileadmin/pdfdownloads/Acts/Companies_Cap.486_%20Cap.486.pdf) |
| `KOR-commercial-act` | 韩国法制研究院的商法附则载第 1212 号法律于 1963 年 1 月 1 日生效。采用该已核实渠道的起点，未用当前法推定以前的成立条件。 | [韩国法制研究院法规库](https://elaw.klri.re.kr/kor_mobile/subjectViewer.do?hseq=18857&type=subject&key=%ec%83%81%eb%b2%95&pCode=104) |
| `MAC-commercial-register` | 澳门法务局记载第 56/99/M 号法令及其核准的《商业登记法典》1999 年 11 月 1 日生效。采用该已核实渠道的起点。 | [澳门印务局法规索引](https://search.bo.dsaj.gov.mo/zh-mo/legismac/type/DL/number/56/99/M) |
| `MEX-commercial-companies` | 墨西哥众议院法库记录 1934 年商事公司总法，国会档案另载该法调整商业公司制度。采用游戏基线。 | [墨西哥众议院法库](https://www.diputados.gob.mx/LeyesBiblio/pdf_mov/Ley_General_de_Sociedades_Mercantiles.pdf) |
| `NGA-registrar-of-companies` | 尼日利亚国家图书馆的公司注册官 1933 年年报记有当年依法新注册 26 家公司。采用游戏基线。 | [尼日利亚国家图书馆](https://nigeriareposit.nln.gov.ng/server/api/core/bitstreams/4415fd52-3d10-4e35-9b3a-583f3028f4f6/content#page=10) |
| `NZL-joint-stock-companies` | 新西兰公司注册机构保存的公开文件记载一家企业于 1881 年依据 1860 年股份公司法成立。采用游戏基线。 | [新西兰 Companies Office 注册文件](https://app.companiesoffice.govt.nz/companies/app/service/services/documents/43EEC0FABD381B00978BAEF09093DD5C#page=3) |
| `OHADA-rccm` | 适用统一商法和公司法下的商事登记渠道。沿革网页的法案表列 1997 年 10 月 1 日，秘书处在官方公报报告记录 1998 年 1 月 1 日，司法材料也采用后者。保守使用 1998 年元旦和各成员《OHADA 条约》对其生效日中较晚的日期。这个窗口不填补各地以前的登记制度。 | [OHADA 成员条约日期与法案沿革](https://www.ohada.org/en/history-of-Ohada/) · [秘书处公报报告](https://biblio.ohada.org/doc_num.php?explnum_id=3963#page=6) · [CCJA 判决](https://senlii.org/en/akn/aa-ohada/judgment/ccja/2004/9/fra@2004-02-26) |
| `RUS-legal-entities` | ILO NATLEX 对俄罗斯第 129-FZ 号法人和个体经营者国家登记联邦法记载 2002 年 7 月 1 日生效。采用该已核实渠道的起点。 | [ILO NATLEX](https://natlex.ilo.org/dyn/natlex2/r/natlex/fe/details?p3_isn=93495) |
| `SGP-companies-register` | 新加坡交易所历史档案记录 1957 年已在当地注册的公司，ACRA 记载后来的 1967 年公司法生效日。采用游戏基线。 | [新加坡交易所披露](https://links.sgx.com/1.0.0/corporate-information/2700) · [ACRA 法规沿革](https://www.acra.gov.sg/regulations/legislation/companies-act/) |
| `TUR-commercial-register` | 土耳其政府法规库保存 1957 年依第 6762 号商法制定并公布的商事登记规章，早于游戏基线。 | [土耳其总统府法规信息系统](https://www.mevzuat.gov.tr/MevzuatMetin/2.3.48604.pdf) |
| `TWN-company-registration` | 台湾地区法务机关所载判决资料记录 1946 年已按当地实施办法登记，采用游戏基线。公司法规沿革里的 1931 年起点不用来推定台湾地区适用日期。 | [法务机关公开档案](https://www.moj.gov.tw/media/2559/7232001020952f371b.pdf?mediaDL=true#page=137) · [公司法沿革](https://law.moea.gov.tw/EngLawContent.aspx?media=downloadPDF&lan=E&id=10053) |
| `USA-state-charter` | 美国国家档案记录田纳西州在 1899 年签发设立公司所需的州特许。采用游戏基线，证据适用于州级可用渠道。 | [美国国家档案](https://catalog.archives.gov/medialz/electronic-records/rg-079/NPS_GA/77000428_NHL.pdf#page=15) |
| `ZAF-companies-act` | 南非司法部门档案确认根据 1926 年公司法登记的公司与 1952 年修法。采用游戏基线。 | [南非司法部门档案](https://www.justice.gov.za/commissions/comm_nel/chapter1_7.pdf) |
