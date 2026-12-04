using System;
using System.Collections.Generic;
using System.Text.Json;

namespace TgLlmBot.Services.Media;

/// <summary>
///     Проверяет Lottie-JSON анимированного стикера до того, как его увидит Skottie.
/// </summary>
/// <remarks>
///     <para>
///         Skottie - нативный код, и защищаться от вредной анимации изнутри него нечем: на 30 000
///         вложенных групп (14 КБ в gzip) он переполняет нативный стек и роняет процесс, на тысячах
///         вложенных групп зависает, а вложенные повторители заставляют рисовать миллионы копий фигур.
///         Дорого обходится и то, что выглядит безобидно: размытие из эффекта или стиля слоя,
///         булевы операции над путями (склейка и смещение контура), сотни заливок одной и той же
///         геометрии. TGS в полкилобайта таким способом съедает гигабайты памяти и минуты процессора.
///         Поэтому анимация сначала проходит дешёвую потоковую проверку - одним проходом
///         <see cref="Utf8JsonReader" />, без построения дерева в памяти и без рекурсии.
///     </para>
///     <para>
///         Пороги подобраны по 124 настоящим анимациям Telegram (стикеры, анимированные эмодзи,
///         анимации интерфейса): глубина вложенности у них не больше 24, слоёв - не больше 243,
///         фигур - не больше 1801, а после разворачивания прекомпозиций - 537 слоёв, 6436 фигур,
///         12 913 вершин путей, 12 939 закрашенных вершин и 14 обводок пунктиром. Эффект слоя у
///         них встречается один - «ADBE Layer Control» (в 4 файлах), склейка путей в режимах
///         сложения, вычитания, пересечения и исключения - в 2 файлах, не больше 12 вершин на
///         склейку и 48 на файл. Стилей слоя, смещения контура, повторителей и растушёвки масок
///         нет ни у одной. Каждый порог оставляет многократный запас, но держит вредные
///         конструкции на порядки ниже размеров, на которых Skottie начинает падать или зависать.
///     </para>
/// </remarks>
public static class LottieAnimationValidator
{
    /// <summary>
    ///     Предел вложенности JSON - объекты и массивы вместе с корнем. Каждая вложенная группа
    ///     фигур добавляет два уровня, так что это около 30 вложенных групп.
    /// </summary>
    public const int MaxDepth = 64;

    /// <summary>
    ///     Предел числа слоёв - в самой анимации и во всех её прекомпозициях вместе.
    /// </summary>
    public const int MaxLayers = 1000;

    /// <summary>
    ///     Предел числа фигур (включая группы и их содержимое) и масок.
    /// </summary>
    public const int MaxShapes = 10_000;

    /// <summary>
    ///     Предел числа ассетов (прекомпозиций и картинок).
    /// </summary>
    public const int MaxAssets = 500;

    /// <summary>
    ///     Предел числа слоёв после разворачивания прекомпозиций по всем ссылкам на них.
    /// </summary>
    public const int MaxExpandedLayers = 5000;

    /// <summary>
    ///     Предел числа фигур после разворачивания прекомпозиций по всем ссылкам на них.
    /// </summary>
    public const int MaxExpandedShapes = 50_000;

    /// <summary>
    ///     Предел вершин геометрии, которую склеивает одна склейка путей в режимах 2–5
    ///     (сложение, вычитание, пересечение, исключение).
    /// </summary>
    /// <remarks>
    ///     Эти режимы Skottie считает булевыми операциями над путями, и цена у них растёт быстрее
    ///     квадрата числа вершин: две пилы по 250 вершин - десятки миллисекунд на кадр, по 1500 -
    ///     полторы минуты и 5 ГБ памяти. Режим 1 (простое объединение контуров) дёшев и не
    ///     ограничивается.
    /// </remarks>
    public const int MaxMergedPathVertices = 500;

    /// <summary>
    ///     Предел вершин всех склеек путей в режимах 2–5 вместе, после разворачивания прекомпозиций.
    /// </summary>
    public const int MaxExpandedMergedPathVertices = 1000;

    /// <summary>
    ///     Предел вершин всей геометрии (путей, эллипсов, прямоугольников, звёзд и масок) после
    ///     разворачивания прекомпозиций.
    /// </summary>
    public const int MaxExpandedPathVertices = 50_000;

    /// <summary>
    ///     Предел закрашенных вершин после разворачивания прекомпозиций: каждая заливка и обводка
    ///     заново рисует всю геометрию, накопленную в её группе до неё, вместе с геометрией
    ///     вложенных групп.
    /// </summary>
    /// <remarks>
    ///     Без этого предела хватает одного пути на 500 вершин и тысячи заливок под ним
    ///     (8 КБ в gzip), чтобы каждый кадр рисовался секунды.
    /// </remarks>
    public const int MaxExpandedPaintedVertices = 50_000;

    /// <summary>
    ///     Предел обводок пунктиром после разворачивания прекомпозиций.
    /// </summary>
    /// <remarks>
    ///     Число штрихов пунктира зависит от длины контура, а её по JSON не узнать: одна обводка
    ///     большого эллипса мелким пунктиром - это до миллиона штрихов (потолок Skia) и сотни
    ///     миллисекунд на кадр.
    /// </remarks>
    public const int MaxExpandedDashedStrokes = 64;

    /// <summary>
    ///     Тип единственного допустимого эффекта слоя: «пользовательский» эффект-контрол.
    /// </summary>
    private const int AllowedLayerEffectType = 5;

    /// <summary>
    ///     Вершин у эллипса: четыре кубические дуги.
    /// </summary>
    private const int EllipseVertices = 4;

    /// <summary>
    ///     Вершин у прямоугольника со скруглёнными углами: четыре стороны и четыре дуги.
    /// </summary>
    private const int RectangleVertices = 8;

    private static ReadOnlySpan<byte> Utf8ByteOrderMark => [0xEF, 0xBB, 0xBF];

    /// <summary>
    ///     Единственный эффект слоя, который встречается в настоящих анимациях Telegram:
    ///     выражение-контрол из After Effects. Skottie его не рисует вовсе.
    /// </summary>
    private static ReadOnlySpan<byte> AllowedLayerEffectName => "ADBE Layer Control"u8;

    /// <summary>
    ///     Проверяет Lottie-JSON.
    /// </summary>
    /// <param name="json">Развёрнутый из gzip JSON анимации.</param>
    /// <returns><see cref="LottieValidationError.None" />, если анимацию можно отдавать Skottie, иначе причина отказа.</returns>
    public static LottieValidationError Validate(ReadOnlySpan<byte> json)
    {
        // Метку порядка байт UTF-8 читатель JSON за значение не считает и спотыкается о неё
        if (json.StartsWith(Utf8ByteOrderMark))
        {
            json = json[Utf8ByteOrderMark.Length..];
        }

        var reader = new Utf8JsonReader(json, new JsonReaderOptions
        {
            // Свой предел глубины срабатывает на уровень раньше предела читателя: так слишком
            // глубокая анимация отличается в результате от битого JSON
            MaxDepth = MaxDepth + 1,
            CommentHandling = JsonCommentHandling.Disallow,
            AllowTrailingCommas = false
        });
        var walker = new StructureWalker();
        try
        {
            while (reader.Read())
            {
                var error = walker.Accept(ref reader);
                if (error is not LottieValidationError.None)
                {
                    return error;
                }
            }
        }
        catch (JsonException)
        {
            return LottieValidationError.MalformedJson;
        }
        catch (InvalidOperationException)
        {
            // Строка с невалидным UTF-8: читатель пропускает её, а падает только перекодирование
            return LottieValidationError.MalformedJson;
        }

        return walker.Complete();
    }

    private static long SaturatingAdd(long left, long right)
    {
        var sum = left + right;
        // Переполнение возможно только при сложении двух положительных чисел
        return sum < left ? long.MaxValue : sum;
    }

    /// <summary>
    ///     Что за контейнер открыт на данном уровне вложенности.
    /// </summary>
    private enum ContainerRole
    {
        Other = 0,
        Root = 1,
        AssetList = 2,
        Asset = 3,
        LayerList = 4,
        Layer = 5,
        ShapeList = 6,
        MaskList = 7,
        Shape = 8,
        Mask = 9,
        EffectList = 10,
        Effect = 11,

        /// <summary>
        ///     Массив вершин пути (<c>"v":[[x,y],...]</c>).
        /// </summary>
        VertexList = 12,

        /// <summary>
        ///     Массив штрихов и пробелов пунктира обводки (<c>"d":[...]</c>).
        /// </summary>
        DashList = 13
    }

    /// <summary>
    ///     Имя свойства, значение которого сейчас будет прочитано, - только те, что важны для проверки.
    /// </summary>
    private enum PropertyKind
    {
        None = 0,
        Other = 1,
        Type = 2,
        Layers = 3,
        Shapes = 4,
        Items = 5,
        Masks = 6,
        Assets = 7,
        ReferenceId = 8,
        Id = 9,
        Effects = 10,
        LayerStyles = 11,
        MatchName = 12,
        Vertices = 13,
        Points = 14,
        MergeMode = 15,
        Dashes = 16,
        Feather = 17
    }

    /// <summary>
    ///     Вид фигуры по её <c>ty</c> - только те, что важны для подсчёта стоимости отрисовки.
    /// </summary>
    private enum ShapeKind
    {
        Other = 0,
        Group = 1,
        Path = 2,
        Ellipse = 3,
        Rectangle = 4,
        Star = 5,
        Fill = 6,
        Stroke = 7,
        GradientFill = 8,
        GradientStroke = 9,
        Merge = 10
    }

    private enum VisitState
    {
        NotVisited = 0,
        InProgress = 1,
        Done = 2
    }

    /// <summary>
    ///     Открытый контейнер JSON: его роль, композиция, которой он принадлежит, и то, что
    ///     о нём нужно знать к моменту, когда он закроется.
    /// </summary>
    private struct Frame
    {
        public Frame(ContainerRole role, int compositionIndex, int owner)
        {
            Role = role;
            CompositionIndex = compositionIndex;
            Owner = owner;
        }

        public ContainerRole Role { get; }

        public int CompositionIndex { get; }

        /// <summary>
        ///     Уровень ближайшей объемлющей фигуры или маски (у самой фигуры - её собственный),
        ///     либо -1: вершины путей и точки звезды засчитываются ей.
        /// </summary>
        public int Owner { get; }

        /// <summary>
        ///     Тип слоя (<c>ty</c>): у прекомпозиции он 0.
        /// </summary>
        public int? LayerType { get; set; }

        /// <summary>
        ///     Ассет, на который ссылается слой (<c>refId</c>).
        /// </summary>
        public string? ReferenceId { get; set; }

        /// <summary>
        ///     Вид фигуры по последнему её <c>ty</c> - как у Skottie, где из повторяющихся ключей
        ///     побеждает последний.
        /// </summary>
        public ShapeKind ShapeKind { get; set; }

        /// <summary>
        ///     Вершин у пути фигуры или маски - наибольшее по ключевым кадрам: на кадр Skottie
        ///     рисует один, интерполированный путь.
        /// </summary>
        public long PathVertices { get; set; }

        /// <summary>
        ///     Наибольшее число в свойстве <c>pt</c> - число лучей звезды.
        /// </summary>
        public double StarPoints { get; set; }

        /// <summary>
        ///     Наибольшее значение режима склейки путей (<c>mm</c>).
        /// </summary>
        public double MergeMode { get; set; }

        /// <summary>
        ///     У обводки есть непустой пунктир.
        /// </summary>
        public bool HasDashes { get; set; }

        /// <summary>
        ///     У группы - вершины геометрии её содержимого, которые она отдаёт наверх.
        /// </summary>
        public long ChildGeometry { get; set; }

        /// <summary>
        ///     У списка фигур - вершины геометрии, накопленной в нём к текущему элементу: её и
        ///     рисует очередная заливка или обводка, её и склеивает очередная склейка путей.
        /// </summary>
        public long Geometry { get; set; }

        /// <summary>
        ///     Число элементов: точек у массива вершин, записей у пунктира.
        /// </summary>
        public long Count { get; set; }

        /// <summary>
        ///     Контейнер лежит внутри свойства <c>pt</c> фигуры - числа в нём могут оказаться
        ///     числом лучей звезды.
        /// </summary>
        public bool InStarPoints { get; set; }

        /// <summary>
        ///     Контейнер лежит внутри растушёвки маски (<c>f</c>).
        /// </summary>
        public bool InFeather { get; set; }

        /// <summary>
        ///     У эффекта встретилось допустимое имя (<c>mn</c>).
        /// </summary>
        public bool HasAllowedEffectName { get; set; }
    }

    /// <summary>
    ///     Сколько чего рисуется в композиции - сама по себе или вместе с прекомпозициями.
    /// </summary>
    private struct RenderCost
    {
        public long Layers;
        public long Shapes;
        public long Vertices;
        public long PaintedVertices;
        public long MergedVertices;
        public long DashedStrokes;

        public void Add(in RenderCost other)
        {
            Layers = SaturatingAdd(Layers, other.Layers);
            Shapes = SaturatingAdd(Shapes, other.Shapes);
            Vertices = SaturatingAdd(Vertices, other.Vertices);
            PaintedVertices = SaturatingAdd(PaintedVertices, other.PaintedVertices);
            MergedVertices = SaturatingAdd(MergedVertices, other.MergedVertices);
            DashedStrokes = SaturatingAdd(DashedStrokes, other.DashedStrokes);
        }

        public readonly LottieValidationError Check()
        {
            if (Layers > MaxExpandedLayers || Shapes > MaxExpandedShapes)
            {
                return LottieValidationError.TooManyInstances;
            }

            if (MergedVertices > MaxExpandedMergedPathVertices)
            {
                return LottieValidationError.MergePathsTooComplex;
            }

            if (Vertices > MaxExpandedPathVertices)
            {
                return LottieValidationError.TooManyVertices;
            }

            if (PaintedVertices > MaxExpandedPaintedVertices)
            {
                return LottieValidationError.TooManyPaintedVertices;
            }

            return DashedStrokes > MaxExpandedDashedStrokes
                ? LottieValidationError.TooManyDashedStrokes
                : LottieValidationError.None;
        }
    }

    /// <summary>
    ///     Композиция: корень анимации или ассет со своими слоями.
    /// </summary>
    private sealed class Composition
    {
        public string? Id { get; set; }

        /// <summary>
        ///     Стоимость слоёв самой композиции, без прекомпозиций.
        /// </summary>
        public RenderCost Cost;

        /// <summary>
        ///     Ассеты, на которые ссылаются слои-прекомпозиции, - по ссылке на каждый такой слой.
        /// </summary>
        public List<string> References { get; } = [];
    }

    /// <summary>
    ///     Потоковый обход структуры: стек открытых контейнеров ограничен <see cref="MaxDepth" />,
    ///     слои, фигуры, вершины и ссылки на прекомпозиции считаются по ходу чтения.
    /// </summary>
    private sealed class StructureWalker
    {
        private readonly List<Composition> _compositions = [];
        private readonly Frame[] _frames = new Frame[MaxDepth];
        private int _depth;
        private int _layers;
        private PropertyKind _property;
        private bool _rootSeen;
        private int _shapes;

        public LottieValidationError Accept(ref Utf8JsonReader reader)
        {
            switch (reader.TokenType)
            {
                case JsonTokenType.PropertyName:
                    _property = Classify(ref reader);
                    // Стили слоя (тени и свечения) - то же размытие, что и у эффектов. У фигуры-звезды
                    // свойство с тем же именем значит другое - её тип
                    return _property is PropertyKind.LayerStyles && _frames[_depth - 1].Role is ContainerRole.Layer
                        ? LottieValidationError.LayerStyle
                        : LottieValidationError.None;
                case JsonTokenType.StartObject:
                    return Open(true);
                case JsonTokenType.StartArray:
                    return Open(false);
                case JsonTokenType.EndObject:
                case JsonTokenType.EndArray:
                    return Close();
                case JsonTokenType.String:
                    return AcceptString(ref reader);
                case JsonTokenType.Number:
                    return AcceptNumber(ref reader);
                default:
                    if (_depth is 0)
                    {
                        // Корень Lottie - объект, а не литерал
                        return LottieValidationError.MalformedJson;
                    }

                    _property = PropertyKind.None;
                    return LottieValidationError.None;
            }
        }

        public LottieValidationError Complete()
        {
            if (!_rootSeen || _depth is not 0)
            {
                return LottieValidationError.MalformedJson;
            }

            return CheckInstances();
        }

        private LottieValidationError Open(bool isObject)
        {
            if (_depth is 0)
            {
                // Корень Lottie - один объект
                if (_rootSeen || !isObject)
                {
                    return LottieValidationError.MalformedJson;
                }

                _rootSeen = true;
                _compositions.Add(new());
                _frames[_depth++] = new(ContainerRole.Root, 0, -1);
                _property = PropertyKind.None;
                return LottieValidationError.None;
            }

            if (_depth >= MaxDepth)
            {
                return LottieValidationError.TooDeep;
            }

            ref var parent = ref _frames[_depth - 1];
            var property = _property;
            var compositionIndex = parent.CompositionIndex;
            var role = isObject ? ObjectRole(parent.Role) : ArrayRole(parent, property);
            switch (parent.Role)
            {
                case ContainerRole.VertexList when !isObject:
                    // Каждый вложенный массив - точка пути
                    parent.Count++;
                    break;
                case ContainerRole.DashList:
                    parent.Count++;
                    break;
            }

            switch (role)
            {
                case ContainerRole.Asset:
                    if (_compositions.Count > MaxAssets)
                    {
                        return LottieValidationError.TooManyAssets;
                    }

                    // Ассет открывает свою композицию: его слои и фигуры считаются за ним
                    compositionIndex = _compositions.Count;
                    _compositions.Add(new());
                    break;
                case ContainerRole.Layer:
                    if (++_layers > MaxLayers)
                    {
                        return LottieValidationError.TooManyLayers;
                    }

                    _compositions[compositionIndex].Cost.Layers++;
                    break;
                case ContainerRole.Shape:
                case ContainerRole.Mask:
                    if (++_shapes > MaxShapes)
                    {
                        return LottieValidationError.TooManyShapes;
                    }

                    _compositions[compositionIndex].Cost.Shapes++;
                    break;
            }

            var owner = role is ContainerRole.Shape or ContainerRole.Mask ? _depth : parent.Owner;
            _frames[_depth] = new(role, compositionIndex, owner)
            {
                InStarPoints = parent.InStarPoints || (parent.Role is ContainerRole.Shape && property is PropertyKind.Points),
                InFeather = parent.InFeather || (parent.Role is ContainerRole.Mask && property is PropertyKind.Feather)
            };
            _depth++;
            _property = PropertyKind.None;
            return LottieValidationError.None;
        }

        private LottieValidationError Close()
        {
            var frame = _frames[--_depth];
            _property = PropertyKind.None;
            if (_depth is 0)
            {
                return LottieValidationError.None;
            }

            ref var parent = ref _frames[_depth - 1];
            var composition = _compositions[frame.CompositionIndex];
            switch (frame.Role)
            {
                case ContainerRole.Layer when frame is { LayerType: 0, ReferenceId: not null }:
                    composition.References.Add(frame.ReferenceId);
                    break;
                case ContainerRole.VertexList when frame.Owner >= 0:
                    ref var pathOwner = ref _frames[frame.Owner];
                    pathOwner.PathVertices = Math.Max(pathOwner.PathVertices, frame.Count);
                    break;
                case ContainerRole.DashList when frame.Count > 0:
                    parent.HasDashes = true;
                    break;
                case ContainerRole.ShapeList when parent.Role is ContainerRole.Shape:
                    parent.ChildGeometry = SaturatingAdd(parent.ChildGeometry, frame.Geometry);
                    break;
                case ContainerRole.Effect when !frame.HasAllowedEffectName:
                    return LottieValidationError.LayerEffect;
                case ContainerRole.Mask:
                    // Маска - тот же контур, и рисуется он ровно один раз
                    composition.Cost.Vertices = SaturatingAdd(composition.Cost.Vertices, frame.PathVertices);
                    composition.Cost.PaintedVertices = SaturatingAdd(composition.Cost.PaintedVertices, frame.PathVertices);
                    break;
                case ContainerRole.Shape:
                    return CloseShape(in frame, ref parent, composition);
            }

            return LottieValidationError.None;
        }

        /// <summary>
        ///     Засчитывает фигуру так же, как её разбирает Skottie: геометрия копится в списке фигур
        ///     своей группы (содержимое вложенной группы - вместе с ней), каждая заливка и обводка
        ///     рисует всё накопленное к ней, склейка путей склеивает всё накопленное.
        /// </summary>
        private static LottieValidationError CloseShape(in Frame frame, ref Frame list, Composition composition)
        {
            switch (frame.ShapeKind)
            {
                case ShapeKind.Group:
                    list.Geometry = SaturatingAdd(list.Geometry, frame.ChildGeometry);
                    break;
                case ShapeKind.Path or ShapeKind.Ellipse or ShapeKind.Rectangle or ShapeKind.Star:
                    var vertices = frame.ShapeKind switch
                    {
                        ShapeKind.Path => frame.PathVertices,
                        ShapeKind.Ellipse => EllipseVertices,
                        ShapeKind.Rectangle => RectangleVertices,
                        // У звезды лучей вдвое меньше, чем вершин: внешняя и внутренняя на каждый
                        _ => frame.StarPoints < long.MaxValue / 4 ? 2 * (long) Math.Ceiling(frame.StarPoints) : long.MaxValue
                    };
                    list.Geometry = SaturatingAdd(list.Geometry, vertices);
                    composition.Cost.Vertices = SaturatingAdd(composition.Cost.Vertices, vertices);
                    break;
                case ShapeKind.Fill or ShapeKind.Stroke or ShapeKind.GradientFill or ShapeKind.GradientStroke:
                    composition.Cost.PaintedVertices = SaturatingAdd(composition.Cost.PaintedVertices, list.Geometry);
                    if (frame.HasDashes && frame.ShapeKind is ShapeKind.Stroke or ShapeKind.GradientStroke)
                    {
                        composition.Cost.DashedStrokes++;
                    }

                    break;
                case ShapeKind.Merge when frame.MergeMode >= 2:
                    // Режимы 2–5 - булевы операции над всей геометрией группы выше склейки
                    if (list.Geometry > MaxMergedPathVertices)
                    {
                        return LottieValidationError.MergePathsTooComplex;
                    }

                    composition.Cost.MergedVertices = SaturatingAdd(composition.Cost.MergedVertices, list.Geometry);
                    break;
            }

            return LottieValidationError.None;
        }

        private LottieValidationError AcceptString(ref Utf8JsonReader reader)
        {
            if (_depth is 0)
            {
                return LottieValidationError.MalformedJson;
            }

            var property = _property;
            _property = PropertyKind.None;
            if (property is PropertyKind.Type)
            {
                // Повторитель и смещение контура запрещены, где бы ни встретились
                if (reader.ValueTextEquals("rp"u8))
                {
                    return LottieValidationError.Repeater;
                }

                if (reader.ValueTextEquals("op"u8))
                {
                    return LottieValidationError.OffsetPath;
                }
            }

            ref var frame = ref _frames[_depth - 1];
            switch (frame.Role)
            {
                case ContainerRole.Layer when property is PropertyKind.ReferenceId:
                    frame.ReferenceId = reader.GetString();
                    break;
                case ContainerRole.Asset when property is PropertyKind.Id:
                    _compositions[frame.CompositionIndex].Id = reader.GetString();
                    break;
                case ContainerRole.Shape when property is PropertyKind.Type:
                    frame.ShapeKind = ClassifyShape(ref reader);
                    break;
                case ContainerRole.Effect when property is PropertyKind.Type:
                    // Тип эффекта - число: строку Skottie не разберёт и опознает эффект по имени
                    return LottieValidationError.LayerEffect;
                case ContainerRole.Effect when property is PropertyKind.MatchName:
                    if (!reader.ValueTextEquals(AllowedLayerEffectName))
                    {
                        return LottieValidationError.LayerEffect;
                    }

                    frame.HasAllowedEffectName = true;
                    break;
            }

            return LottieValidationError.None;
        }

        private LottieValidationError AcceptNumber(ref Utf8JsonReader reader)
        {
            if (_depth is 0)
            {
                return LottieValidationError.MalformedJson;
            }

            var property = _property;
            _property = PropertyKind.None;
            ref var frame = ref _frames[_depth - 1];
            var isLayerType = frame.Role is ContainerRole.Layer && property is PropertyKind.Type;
            var isEffectType = frame.Role is ContainerRole.Effect && property is PropertyKind.Type;
            var isMergeMode = frame.Role is ContainerRole.Shape && property is PropertyKind.MergeMode;
            var isStarPoints = frame.InStarPoints || (frame.Role is ContainerRole.Shape && property is PropertyKind.Points);
            var isFeather = frame.InFeather || (frame.Role is ContainerRole.Mask && property is PropertyKind.Feather);
            if (!(isLayerType || isEffectType || isMergeMode || isStarPoints || isFeather))
            {
                // Остальные числа - координаты, цвета, моменты кадров: разбирать их незачем
                return LottieValidationError.None;
            }

            if (!reader.TryGetDouble(out var value) || !double.IsFinite(value))
            {
                // Число за пределами double там, где его значение важно, - такой анимации доверять нечего
                return LottieValidationError.MalformedJson;
            }

            if (isLayerType && value is > int.MinValue and < int.MaxValue)
            {
                // Skottie приводит тип слоя к целому отбрасыванием дробной части - так же и здесь
                frame.LayerType = (int) Math.Truncate(value);
            }

            if (isEffectType && value is not AllowedLayerEffectType)
            {
                // Эффект с другим типом Skottie опознает по типу, даже если имя у него безобидное
                return LottieValidationError.LayerEffect;
            }

            if (isMergeMode)
            {
                frame.MergeMode = Math.Max(frame.MergeMode, value);
            }

            if (isStarPoints)
            {
                // Число лучей звезды: в анимированном свойстве берётся наибольшее из всех чисел -
                // заодно с моментами ключевых кадров, что только завышает оценку
                ref var star = ref _frames[frame.Owner];
                star.StarPoints = Math.Max(star.StarPoints, Math.Abs(value));
            }

            return isFeather && value is not 0
                ? LottieValidationError.MaskFeather
                : LottieValidationError.None;
        }

        /// <summary>
        ///     Разворачивает прекомпозиции так же, как Skottie: на каждую ссылку - своя копия
        ///     композиции со всеми её слоями, фигурами и вершинами. Обход без рекурсии, каждая
        ///     композиция считается один раз.
        /// </summary>
        private LottieValidationError CheckInstances()
        {
            // Ассет с повторяющимся id Skottie берёт последним, так же и здесь
            var compositionsById = new Dictionary<string, int>(StringComparer.Ordinal);
            for (var i = 1; i < _compositions.Count; i++)
            {
                var id = _compositions[i].Id;
                if (!string.IsNullOrEmpty(id))
                {
                    compositionsById[id] = i;
                }
            }

            var expanded = new RenderCost[_compositions.Count];
            var states = new VisitState[_compositions.Count];
            var pending = new Stack<(int Composition, int NextReference)>();
            states[0] = VisitState.InProgress;
            expanded[0] = _compositions[0].Cost;
            pending.Push((0, 0));
            while (pending.Count > 0)
            {
                var (index, next) = pending.Pop();
                var references = _compositions[index].References;
                if (next == references.Count)
                {
                    // Композиция посчитана целиком - с ней и всеми её прекомпозициями
                    var error = expanded[index].Check();
                    if (error is not LottieValidationError.None)
                    {
                        return error;
                    }

                    states[index] = VisitState.Done;
                    continue;
                }

                if (!compositionsById.TryGetValue(references[next], out var child))
                {
                    // Ссылку на несуществующий ассет Skottie пропускает - разворачивать нечего
                    pending.Push((index, next + 1));
                    continue;
                }

                switch (states[child])
                {
                    case VisitState.Done:
                        expanded[index].Add(in expanded[child]);
                        var error = expanded[index].Check();
                        if (error is not LottieValidationError.None)
                        {
                            return error;
                        }

                        pending.Push((index, next + 1));
                        break;
                    case VisitState.InProgress:
                        return LottieValidationError.PrecompositionCycle;
                    default:
                        // К этой же ссылке вернёмся, когда прекомпозиция будет посчитана целиком
                        pending.Push((index, next));
                        states[child] = VisitState.InProgress;
                        expanded[child] = _compositions[child].Cost;
                        pending.Push((child, 0));
                        break;
                }
            }

            return LottieValidationError.None;
        }

        private static PropertyKind Classify(ref Utf8JsonReader reader)
        {
            if (reader.ValueTextEquals("ty"u8))
            {
                return PropertyKind.Type;
            }

            if (reader.ValueTextEquals("it"u8))
            {
                return PropertyKind.Items;
            }

            if (reader.ValueTextEquals("v"u8))
            {
                return PropertyKind.Vertices;
            }

            if (reader.ValueTextEquals("shapes"u8))
            {
                return PropertyKind.Shapes;
            }

            if (reader.ValueTextEquals("layers"u8))
            {
                return PropertyKind.Layers;
            }

            if (reader.ValueTextEquals("refId"u8))
            {
                return PropertyKind.ReferenceId;
            }

            if (reader.ValueTextEquals("id"u8))
            {
                return PropertyKind.Id;
            }

            if (reader.ValueTextEquals("assets"u8))
            {
                return PropertyKind.Assets;
            }

            if (reader.ValueTextEquals("masksProperties"u8))
            {
                return PropertyKind.Masks;
            }

            if (reader.ValueTextEquals("ef"u8))
            {
                return PropertyKind.Effects;
            }

            if (reader.ValueTextEquals("sy"u8))
            {
                return PropertyKind.LayerStyles;
            }

            if (reader.ValueTextEquals("mn"u8))
            {
                return PropertyKind.MatchName;
            }

            if (reader.ValueTextEquals("pt"u8))
            {
                return PropertyKind.Points;
            }

            if (reader.ValueTextEquals("mm"u8))
            {
                return PropertyKind.MergeMode;
            }

            if (reader.ValueTextEquals("d"u8))
            {
                return PropertyKind.Dashes;
            }

            if (reader.ValueTextEquals("f"u8))
            {
                return PropertyKind.Feather;
            }

            return PropertyKind.Other;
        }

        private static ShapeKind ClassifyShape(ref Utf8JsonReader reader)
        {
            if (reader.ValueTextEquals("gr"u8))
            {
                return ShapeKind.Group;
            }

            if (reader.ValueTextEquals("sh"u8))
            {
                return ShapeKind.Path;
            }

            if (reader.ValueTextEquals("el"u8))
            {
                return ShapeKind.Ellipse;
            }

            if (reader.ValueTextEquals("rc"u8))
            {
                return ShapeKind.Rectangle;
            }

            if (reader.ValueTextEquals("sr"u8))
            {
                return ShapeKind.Star;
            }

            if (reader.ValueTextEquals("fl"u8))
            {
                return ShapeKind.Fill;
            }

            if (reader.ValueTextEquals("st"u8))
            {
                return ShapeKind.Stroke;
            }

            if (reader.ValueTextEquals("gf"u8))
            {
                return ShapeKind.GradientFill;
            }

            if (reader.ValueTextEquals("gs"u8))
            {
                return ShapeKind.GradientStroke;
            }

            return reader.ValueTextEquals("mm"u8) ? ShapeKind.Merge : ShapeKind.Other;
        }

        private static ContainerRole ObjectRole(ContainerRole parentRole)
        {
            return parentRole switch
            {
                ContainerRole.AssetList => ContainerRole.Asset,
                ContainerRole.LayerList => ContainerRole.Layer,
                ContainerRole.ShapeList => ContainerRole.Shape,
                // Маски - те же контуры, что и фигуры, и считаются наравне с ними
                ContainerRole.MaskList => ContainerRole.Mask,
                ContainerRole.EffectList => ContainerRole.Effect,
                _ => ContainerRole.Other
            };
        }

        private static ContainerRole ArrayRole(in Frame parent, PropertyKind property)
        {
            return (parent.Role, property) switch
            {
                (ContainerRole.Root, PropertyKind.Layers) => ContainerRole.LayerList,
                (ContainerRole.Root, PropertyKind.Assets) => ContainerRole.AssetList,
                (ContainerRole.Asset, PropertyKind.Layers) => ContainerRole.LayerList,
                (ContainerRole.Layer, PropertyKind.Shapes) => ContainerRole.ShapeList,
                (ContainerRole.Layer, PropertyKind.Masks) => ContainerRole.MaskList,
                (ContainerRole.Layer, PropertyKind.Effects) => ContainerRole.EffectList,
                (ContainerRole.Shape, PropertyKind.Items) => ContainerRole.ShapeList,
                (ContainerRole.Shape, PropertyKind.Dashes) => ContainerRole.DashList,
                // Массив вершин - где угодно внутри фигуры или маски: в пути, в ключевых кадрах пути
                (_, PropertyKind.Vertices) when parent.Owner >= 0 => ContainerRole.VertexList,
                _ => ContainerRole.Other
            };
        }
    }
}
