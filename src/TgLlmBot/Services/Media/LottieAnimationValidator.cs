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
///         Поэтому анимация сначала проходит дешёвую потоковую проверку - одним проходом
///         <see cref="Utf8JsonReader" />, без построения дерева в памяти и без рекурсии.
///     </para>
///     <para>
///         Пороги подобраны по 124 настоящим анимациям Telegram (стикеры, анимированные эмодзи,
///         анимации интерфейса): глубина вложенности у них не больше 24, слоёв - не больше 243,
///         фигур - не больше 1801, а после разворачивания прекомпозиций - 537 слоёв и 6436 фигур.
///         Каждый порог оставляет многократный запас, но держит вредные конструкции на порядки
///         ниже размеров, на которых Skottie начинает падать или зависать.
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

    private static ReadOnlySpan<byte> Utf8ByteOrderMark => [0xEF, 0xBB, 0xBF];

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
        Shape = 8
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
        Id = 9
    }

    private enum VisitState
    {
        NotVisited = 0,
        InProgress = 1,
        Done = 2
    }

    /// <summary>
    ///     Открытый контейнер JSON: его роль, композиция, которой он принадлежит, и - у слоёв -
    ///     то, что нужно для разворачивания прекомпозиций.
    /// </summary>
    private struct Frame
    {
        public Frame(ContainerRole role, int compositionIndex)
        {
            Role = role;
            CompositionIndex = compositionIndex;
            LayerType = null;
            ReferenceId = null;
        }

        public ContainerRole Role { get; }

        public int CompositionIndex { get; }

        /// <summary>
        ///     Тип слоя (<c>ty</c>): у прекомпозиции он 0.
        /// </summary>
        public int? LayerType { get; set; }

        /// <summary>
        ///     Ассет, на который ссылается слой (<c>refId</c>).
        /// </summary>
        public string? ReferenceId { get; set; }
    }

    /// <summary>
    ///     Композиция: корень анимации или ассет со своими слоями.
    /// </summary>
    private sealed class Composition
    {
        public string? Id { get; set; }

        public int Layers { get; set; }

        public int Shapes { get; set; }

        /// <summary>
        ///     Ассеты, на которые ссылаются слои-прекомпозиции, - по ссылке на каждый такой слой.
        /// </summary>
        public List<string> References { get; } = [];
    }

    /// <summary>
    ///     Потоковый обход структуры: стек открытых контейнеров ограничен <see cref="MaxDepth" />,
    ///     слои, фигуры и ссылки на прекомпозиции считаются по ходу чтения.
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
                    return LottieValidationError.None;
                case JsonTokenType.StartObject:
                    return Open(true);
                case JsonTokenType.StartArray:
                    return Open(false);
                case JsonTokenType.EndObject:
                case JsonTokenType.EndArray:
                    Close();
                    return LottieValidationError.None;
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
                _frames[_depth++] = new(ContainerRole.Root, 0);
                _property = PropertyKind.None;
                return LottieValidationError.None;
            }

            if (_depth >= MaxDepth)
            {
                return LottieValidationError.TooDeep;
            }

            var parent = _frames[_depth - 1];
            var compositionIndex = parent.CompositionIndex;
            var role = isObject ? ObjectRole(parent.Role) : ArrayRole(parent.Role, _property);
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

                    _compositions[compositionIndex].Layers++;
                    break;
                case ContainerRole.Shape:
                    if (++_shapes > MaxShapes)
                    {
                        return LottieValidationError.TooManyShapes;
                    }

                    _compositions[compositionIndex].Shapes++;
                    break;
            }

            _frames[_depth++] = new(role, compositionIndex);
            _property = PropertyKind.None;
            return LottieValidationError.None;
        }

        private void Close()
        {
            var frame = _frames[--_depth];
            if (frame is { Role: ContainerRole.Layer, LayerType: 0, ReferenceId: not null })
            {
                _compositions[frame.CompositionIndex].References.Add(frame.ReferenceId);
            }

            _property = PropertyKind.None;
        }

        private LottieValidationError AcceptString(ref Utf8JsonReader reader)
        {
            if (_depth is 0)
            {
                return LottieValidationError.MalformedJson;
            }

            var property = _property;
            _property = PropertyKind.None;
            if (property is PropertyKind.Type && reader.ValueTextEquals("rp"u8))
            {
                return LottieValidationError.Repeater;
            }

            ref var frame = ref _frames[_depth - 1];
            if (property is PropertyKind.ReferenceId && frame.Role is ContainerRole.Layer)
            {
                frame.ReferenceId = reader.GetString();
            }
            else if (property is PropertyKind.Id && frame.Role is ContainerRole.Asset)
            {
                _compositions[frame.CompositionIndex].Id = reader.GetString();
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
            if (property is PropertyKind.Type
                && frame.Role is ContainerRole.Layer
                && reader.TryGetDouble(out var value)
                && value is > int.MinValue and < int.MaxValue)
            {
                // Skottie приводит тип слоя к целому отбрасыванием дробной части - так же и здесь
                frame.LayerType = (int) Math.Truncate(value);
            }

            return LottieValidationError.None;
        }

        /// <summary>
        ///     Разворачивает прекомпозиции так же, как Skottie: на каждую ссылку - своя копия
        ///     композиции со всеми её слоями и фигурами. Обход без рекурсии, каждая композиция
        ///     считается один раз.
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

            var expandedLayers = new long[_compositions.Count];
            var expandedShapes = new long[_compositions.Count];
            var states = new VisitState[_compositions.Count];
            var pending = new Stack<(int Composition, int NextReference)>();
            states[0] = VisitState.InProgress;
            expandedLayers[0] = _compositions[0].Layers;
            expandedShapes[0] = _compositions[0].Shapes;
            pending.Push((0, 0));
            while (pending.Count > 0)
            {
                var (index, next) = pending.Pop();
                var references = _compositions[index].References;
                if (next == references.Count)
                {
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
                        expandedLayers[index] += expandedLayers[child];
                        expandedShapes[index] += expandedShapes[child];
                        if (expandedLayers[index] > MaxExpandedLayers || expandedShapes[index] > MaxExpandedShapes)
                        {
                            return LottieValidationError.TooManyInstances;
                        }

                        pending.Push((index, next + 1));
                        break;
                    case VisitState.InProgress:
                        return LottieValidationError.PrecompositionCycle;
                    default:
                        // К этой же ссылке вернёмся, когда прекомпозиция будет посчитана целиком
                        pending.Push((index, next));
                        states[child] = VisitState.InProgress;
                        expandedLayers[child] = _compositions[child].Layers;
                        expandedShapes[child] = _compositions[child].Shapes;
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

            return PropertyKind.Other;
        }

        private static ContainerRole ObjectRole(ContainerRole parentRole)
        {
            return parentRole switch
            {
                ContainerRole.AssetList => ContainerRole.Asset,
                ContainerRole.LayerList => ContainerRole.Layer,
                // Маски - те же контуры, что и фигуры, и считаются наравне с ними
                ContainerRole.ShapeList or ContainerRole.MaskList => ContainerRole.Shape,
                _ => ContainerRole.Other
            };
        }

        private static ContainerRole ArrayRole(ContainerRole parentRole, PropertyKind property)
        {
            return (parentRole, property) switch
            {
                (ContainerRole.Root, PropertyKind.Layers) => ContainerRole.LayerList,
                (ContainerRole.Root, PropertyKind.Assets) => ContainerRole.AssetList,
                (ContainerRole.Asset, PropertyKind.Layers) => ContainerRole.LayerList,
                (ContainerRole.Layer, PropertyKind.Shapes) => ContainerRole.ShapeList,
                (ContainerRole.Layer, PropertyKind.Masks) => ContainerRole.MaskList,
                (ContainerRole.Shape, PropertyKind.Items) => ContainerRole.ShapeList,
                _ => ContainerRole.Other
            };
        }
    }
}
