<h1 align="center">
  <img src=".github/stargate-colossus.svg" width="100%" alt="StarGate: Colossus">
</h1>

<p align="center">
  <strong>StarGate: Colossus — русскоязычная сборка Space Station 14 на базе <a href="https://github.com/Monolith-Station/Monolith">Monolith</a></strong>
</p>

<p align="center">
  <a href="https://discord.gg/sector-colossus"><strong>Discord</strong></a> ·
  <a href="https://wiki.deadspace14.net/Фронтир:Заглавная_страница">Вики</a> ·
  <a href="https://boosty.to/frontierds">Поддержать проект</a>
</p>

## Первый вылет

Соберите экипаж и выберите шаттл на верфи. Отправляйтесь за рудой на астероиды, берите заказы на доставку или готовьтесь к боевой экспедиции.

1. Установите [Space Station 14](https://store.steampowered.com/app/1255460/Space_Station_14/) или [Space Station Beyond](https://store.steampowered.com/app/3731580/Space_Station_Beyond/) в Steam.
2. В [Discord проекта](https://discord.gg/sector-colossus) уточните правила и адрес сервера.
3. Откройте лаунчер и подключитесь к серверу по адресу.

## Локальный запуск

Понадобятся Git, Python 3 и .NET SDK 10.0.400 или более новая версия SDK в ветке 10.0 согласно [global.json](global.json).

### Сборка

```sh
git clone https://github.com/SS14SCM/SectorColoss.git
cd SectorColoss
python RUN_THIS.py
dotnet build --configuration DebugOpt
```

При первом запуске `RUN_THIS.py` загружает [RobustToolbox](RobustToolbox) и вложенные подмодули.

### Сервер и клиент в Windows

Откройте два окна PowerShell в папке `SectorColoss`. В первом запустите сервер с генерацией сектора, чтобы на карте появились астероиды, туманности и станции.

```powershell
.\runserver.bat --cvar worldgen.enabled=true --cvar game.defaultpreset=MonoStandard
```

Во втором запустите клиент и подключитесь к `localhost`.

```powershell
.\runclient.bat
```

## Участие в разработке

Нашли ошибку? [Создайте задачу](https://github.com/SS14SCM/SectorColoss/issues/new/choose) и опишите, как её повторить, чего вы ожидали и что произошло в игре.

Если хотите предложить изменение, обсудите идею в [Discord](https://discord.gg/sector-colossus). Подготовьте правки в отдельной ветке и откройте pull request в `main`. В описании укажите, что изменилось для игроков и как вы это проверили.

[Документация SS14](https://docs.spacestation14.io/) · [Шаблон pull request](.github/PULL_REQUEST_TEMPLATE.md) · [История и авторы до импорта](https://github.com/Covral/Monolith-DS/commits/f6ba30c315671232b0e2583ef7202f1dea7db6d5/)

## Собственные разработки

Команда **StarGate: Colossus** разрабатывает код и ресурсы в каталогах `_SCM`. Основные авторы — **Covral**, **CQuarian** и другие контрибьюторы проекта.

## Лицензия

Основная лицензия сборки — [GNU AGPL v3](LICENSE). Условия отдельных файлов указаны в заголовках SPDX, локальных лицензиях и метаданных ресурсов. Сохраняйте уведомления об авторстве и лицензиях при переносе файлов.

[Первоначальная MIT-лицензия SectorColoss](LICENSES/SectorColoss-MIT.txt) относится к исходному репозиторию до импорта и не меняет лицензии Monolith-DS. Для материалов сторонних проектов действуют их собственные условия.

### Происхождение кода

По умолчанию, оригинальный код, внесенный в кодовую базу Monolith после коммита 04d8ce483f638320d1b85a7aaacdf01442757363, распространяется под Mozilla Public License версии 2.0 с удаленным Приложением B. Подробнее в [MPL 2.0](LICENSES/MPL-2.0.txt).

Контент, внесенный в Frontier после коммита [2fca06eaba205ae6fe3aceb8ae2a0594f0effee0](https://github.com/new-frontiers-14/frontier-station-14/commit/2fca06eaba205ae6fe3aceb8ae2a0594f0effee0), лицензирован под GNU Affero General Public License версии 3.0, если не указано иное. Подробнее в [AGPL v3](LICENSE-AGPLv3.txt).

Контент, внесенный в Frontier до коммита [2fca06eaba205ae6fe3aceb8ae2a0594f0effee0](https://github.com/new-frontiers-14/frontier-station-14/commit/2fca06eaba205ae6fe3aceb8ae2a0594f0effee0), лицензирован под лицензией MIT, если не указано иное. Подробнее в [MIT](LICENSE-MIT.TXT).

[2fca06eaba205ae6fe3aceb8ae2a0594f0effee0](https://github.com/new-frontiers-14/frontier-station-14/commit/2fca06eaba205ae6fe3aceb8ae2a0594f0effee0) был создан 1 июля 2024 года в 16:04 UTC.

Большинство ассетов лицензированы под CC-BY-SA 3.0, если не указано иное. Ассеты имеют свою лицензию и информацию об авторских правах в файле метаданных. [Пример](https://github.com/space-wizards/space-station-14/blob/master/Resources/Textures/Objects/Tools/crowbar.rsi/meta.json).

Обратите внимание, что некоторые ассеты лицензированы под некоммерческой лицензией CC-BY-NC-SA 3.0 или аналогичными некоммерческими лицензиями, и их необходимо будет удалить, если вы хотите использовать этот проект в коммерческих целях.

## Атрибуция

В основе сборки лежит [Space Station 14](https://github.com/space-wizards/space-station-14) (MIT). Заимствования из других проектов обычно лежат в отдельных подкаталогах. Часть файлов изменена, а у некоторых заимствований отдельного подкаталога нет.

<details>
<summary>Проекты, подкаталоги и лицензии</summary>

| Подкаталог | Проект | Лицензия |
|--------------|-----------|---------|
| `_CD` | [Cosmatic Drift](https://github.com/cosmatic-drift-14/cosmatic-drift) | MIT |
| `_CorvaxNext` | [Corvax Next](https://github.com/space-syndicate/space-station-14-next) | AGPL 3.0 |
| `_Cresent` | [Hullrot](https://github.com/Sector-Crescent/Hullrot) | AGPL 3.0 |
| `_DV` | [Delta-V](https://github.com/DeltaV-Station/Delta-v) | AGPL 3.0 |
| `_EE` **или** `_EinsteinEngines` | [Einstein Engines](https://github.com/Simple-Station/Einstein-Engines) | AGPL 3.0 |
| `_EstacaoPirata` | [Estacao Pirata](https://github.com/Day-OS/estacao-pirata-14) | AGPL 3.0 |
| `_FarHorizons` | [Far Horizons](https://github.com/Far-Horizons-SS14/Far-Horizons-SS14) | MIT |
| `_Funkystation` | [Funky Station](https://github.com/funky-station/funky-station) | AGPL 3.0 |
| `_Goobstation` **или** `_Shitmed` | [Goob Station](https://github.com/Goob-Station/Goob-Station) | AGPL 3.0 |
| `_Harmony` | [Harmony](https://github.com/ss14-harmony/ss14-harmony) | AGPL 3.0 |
| `_Impstation` | [Impstation](https://github.com/impstation/imp-station-14) | AGPL 3.0 |
| `_Lua` | [LuaCorp](https://github.com/Lua-Frontier/sector-frontier-14) | AGPL 3.0 |
| `_Moffstation` | [Moff Station](https://github.com/moff-station/moff-station-14) | MIT |
| `_Mono` | [Monolith](https://github.com/Monolith-Station/Monolith) | AGPL 3.0 |
| `_NF` | [Frontier Station](https://github.com/new-frontiers-14/frontier-station-14) | AGPL 3.0 |
| `_Obelisk` | [Obelisk](https://github.com/Obelisk-Sector/Obelisk) | AGPL 3.0 |
| `_RMC14` | [RMC-14](https://github.com/RMC-14/RMC-14) | MIT |
| `_SCP` | [Fire Station](https://github.com/space-sunrise/project-fire) | MIT |
| `_SimpleStation` | [Simple Station](https://github.com/Gary412/SimpleStation14) | MIT |
| `_StarLight` | [Star Light](https://github.com/ss14Starlight/space-station-14) | MIT |
| `Nyanotrasen` | [Nyanotrasen](https://github.com/Nyanotrasen/Nyanotrasen) | MIT |

</details>
