# Stillday

Откройте проект в Unity 6000.3.27f1 с URP, загрузите [StationExteriorV1](Assets/LevelDesign/Station/Exterior/StationExteriorV1.unity) и нажмите **Play**. Игрок появится на лесной дороге перед КПП.

## Структура проекта

| Папка | Содержимое |
| --- | --- |
| [Docs](Docs/) | [Геймдизайнерский документ](Docs/Stillday_GDD.docx), [текстовая версия](Docs/Stillday_GDD.md) и ранние материалы в Archive |
| [Assets/_Project](Assets/_Project/) | Общие ресурсы игры, модель и анимации игрока, ввод, звук и настройки рендеринга |
| [Scripts](Assets/_Project/Scripts/) | Управление игроком, взаимодействие с предметами, звук, механика КПП и инструменты редактора |
| [Exterior](Assets/LevelDesign/Station/Exterior/) | Рабочая сцена, дорога, КПП в Checkpoint и лес в Woodland |
| [Facade](Assets/LevelDesign/Station/Facade/) | Фасады, окна, навес, мачта и верхнее остекление |
| [Structure](Assets/LevelDesign/Station/Structure/) | Материалы и общие сетки комнат, переходов, лестниц и перекрытий |
| [Greybox](Assets/LevelDesign/Station/Greybox/) | Тестовая сцена и ресурсы исходной планировки |

## Работа со станцией

Крыши и потолки скрываются группой `STILLDAY_STRUCTURE/00_Roofs and ceilings`. Для проверки маршрутов во время игры отключите нужные створки в `STILLDAY_STRUCTURE/01_Route doors`.

| Маршрут | Створки |
| --- | --- |
| Основной через атриум | C02 |
| A через склад и приямок | C14 и N3. C15 ведёт обратно в атриум |
| B через диагностику | C08 и C09 |

Генератор в **Tools → Station** работает с [исходным планом](Assets/LevelDesign/Station/station_layout_v4_story.json). Для экспериментов используйте **Create Test Scene**. Повторный запуск **Generate Greybox** в рабочей сцене заменит ручные изменения внутри `STATION_GREYBOX_GENERATED`.

В [StationGreybox](Assets/LevelDesign/Station/Greybox/StationGreybox.unity) двери переключаются командами **Toggle G1** и **Toggle G2**. Отчёты команд **Validate Routes** и **Validate Corridor Perimeter** сохраняются в `Library/StationGreybox/`.
