using System;
using System.Globalization;
using Avalonia.Data.Converters;
using TT_Lab.Assets;
using TT_Lab.ViewModels.Composite;

namespace TT_Lab.ValueConverters;

internal class PrimitiveWrapperConverter<T> : IValueConverter where T : IComparable
{
    public Object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value == null ? null : new PrimitiveWrapperViewModel<T>((T)value);
    }

    public Object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return value == null ? null : ((PrimitiveWrapperViewModel<T>)value).Value;
    }
}

internal class PrimitiveWrapperBackConverter<T> : IValueConverter where T : IComparable
{
    private readonly PrimitiveWrapperConverter<T> _converter = new();

    public Object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return _converter.ConvertBack(value, targetType, parameter, culture);
    }

    public Object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        return _converter.Convert(value, targetType, parameter, culture);
    }
}

// Because Microsoft didn't implement XAML 2009 standard in compiled markup yet :(

internal class PrimitiveWrapperConverterLabUri : PrimitiveWrapperConverter<LabURI>
{
}

internal class PrimitiveWrapperConverterInt16 : PrimitiveWrapperConverter<Int16>
{
}

internal class PrimitiveWrapperConverterInt32 : PrimitiveWrapperConverter<Int32>
{
}

internal class PrimitiveWrapperConverterSingle : PrimitiveWrapperConverter<Single>
{
}

internal class PrimitiveWrapperConverterUInt32 : PrimitiveWrapperConverter<UInt32>
{
}

internal class PrimitiveWrapperConverterUInt64 : PrimitiveWrapperConverter<UInt64>
{
}

internal class PrimitiveWrapperBackConverterByte : PrimitiveWrapperBackConverter<Byte>
{
}

internal class PrimitiveWrapperBackConverterInt16 : PrimitiveWrapperBackConverter<Int16>
{
}

internal class PrimitiveWrapperBackConverterUInt16 : PrimitiveWrapperBackConverter<UInt16>
{
}

internal class PrimitiveWrapperBackConverterUInt64 : PrimitiveWrapperBackConverter<UInt64>
{
}

internal class PrimitiveWrapperBackConverterLabUri : PrimitiveWrapperBackConverter<LabURI>
{
}