# World map provenance

Made with Natural Earth. Free vector and raster map data @ naturalearthdata.com.

Natural Earth releases its raster and vector map data into the public domain and permits commercial use, modification, and distribution. Attribution is optional. See [Natural Earth terms of use](https://www.naturalearthdata.com/about/terms-of-use/).

The three 1:50m GeoJSON source files are from Natural Earth vector v5.1.2, commit `f1890d9f152c896d250a77557a5751a93d494776`.

| Input | Role | SHA-256 |
| --- | --- | --- |
| [ne_50m_land.geojson](https://raw.githubusercontent.com/nvkelso/natural-earth-vector/f1890d9f152c896d250a77557a5751a93d494776/geojson/ne_50m_land.geojson) | Land and island mask | `e874b27a51d146452be360cafb3cc50c86001074a67d534113e6534682f9826b` |
| [ne_50m_coastline.geojson](https://raw.githubusercontent.com/nvkelso/natural-earth-vector/f1890d9f152c896d250a77557a5751a93d494776/geojson/ne_50m_coastline.geojson) | Natural ocean shoreline | `271f1c4c1908312bac6b29d158ea1356544beafc129f260005300913aa5ea283` |
| [ne_50m_populated_places_simple.geojson](https://raw.githubusercontent.com/nvkelso/natural-earth-vector/f1890d9f152c896d250a77557a5751a93d494776/geojson/ne_50m_populated_places_simple.geojson) | Latitude, longitude and ISO identifiers for region seeds | `8e70756b39fae9bcdc1e332bfc510c024c5edd3a13203ffd20092ee37b61d978` |

The converter joins populated places to the project’s economic atlas. It assigns land pixels to the nearest eligible seed by great-circle distance and limits candidate seeds to the same landmass when possible. Landmasses without seeds receive a single region ID. The map is a game economic visualization, with a separate natural ocean coastline layer. No administrative boundary or disputed-line datasets are used. The equirectangular extent is 180°W–180°E and 60°S–90°N.

The game reads the generated geometry locally through `LooseData`. Regenerate with `python -B dev_tests/atlas_geo/generate.py` (JSON on stdout). Use `--source-dir` with local copies of the three pinned inputs to regenerate offline. `python -B dev_tests/atlas_geo/verify.py --regenerate` checks the committed artifact against regeneration. The converter requires NumPy, SciPy and Shapely. Verified with Python 3.14.6, NumPy 2.5.3, SciPy 1.18.1 and Shapely 2.1.2 (GEOS 3.13.1).
