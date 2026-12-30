using System.Globalization;

namespace HrmApi.Application.Features.VariablePay;

/// <summary>Lỗi công thức, câu đọc được cho người khai lương.</summary>
public sealed class FormulaException(string message) : Exception(message);

/// <summary>
/// Công thức lương: số, biến, + - * /, so sánh, AND OR và vài hàm. Tự phân tích nên không chạy được mã lạ.
/// Số thập phân viết bằng dấu chấm, tham số của hàm cách nhau bằng dấu phẩy hoặc chấm phẩy.
/// </summary>
public sealed class FormulaExpression
{
    private const int MaxLength = 2000;
    private const int MaxDepth = 60;

    private delegate decimal Node(IReadOnlyDictionary<string, decimal> values);

    private readonly string _text;
    private readonly Node _root;
    private readonly HashSet<string> _names = new(StringComparer.Ordinal);
    private int _position;
    private int _depth;

    private FormulaExpression(string text)
    {
        _text = text;
        _root = Or();
        Skip();
        if (_position < _text.Length)
        {
            throw Unexpected();
        }
    }

    /// <summary>Các biến có trong công thức.</summary>
    public IReadOnlyCollection<string> Names => _names;

    public static FormulaExpression Parse(string? text)
        => string.IsNullOrWhiteSpace(text) ? throw new FormulaException("Công thức đang trống.")
            : text.Length > MaxLength ? throw new FormulaException($"Công thức dài quá {MaxLength} ký tự.")
            : new FormulaExpression(text.ToUpperInvariant());

    public decimal Evaluate(IReadOnlyDictionary<string, decimal> values)
    {
        try
        {
            return _root(values);
        }
        catch (OverflowException)
        {
            throw new FormulaException("Kết quả công thức quá lớn.");
        }
    }

    private Node Or()
    {
        if (++_depth > MaxDepth)
        {
            throw new FormulaException("Công thức lồng nhau quá nhiều lớp.");
        }

        Node left = And();
        while (Word("OR"))
        {
            Node a = left, b = And();
            left = v => a(v) != 0 || b(v) != 0 ? 1 : 0;
        }

        _depth--;
        return left;
    }

    private Node And()
    {
        Node left = Compare();
        while (Word("AND"))
        {
            Node a = left, b = Compare();
            left = v => a(v) != 0 && b(v) != 0 ? 1 : 0;
        }

        return left;
    }

    private Node Compare()
    {
        Node a = Sum();
        foreach (string sign in (string[])["<=", ">=", "<>", "=", "<", ">"])
        {
            if (Take(sign))
            {
                Node b = Sum();
                return sign switch
                {
                    "<=" => v => a(v) <= b(v) ? 1 : 0,
                    ">=" => v => a(v) >= b(v) ? 1 : 0,
                    "<>" => v => a(v) != b(v) ? 1 : 0,
                    "=" => v => a(v) == b(v) ? 1 : 0,
                    "<" => v => a(v) < b(v) ? 1 : 0,
                    _ => v => a(v) > b(v) ? 1 : 0,
                };
            }
        }

        return a;
    }

    private Node Sum()
    {
        Node left = Product();
        while (true)
        {
            Node a = left;
            if (Take("+"))
            {
                Node b = Product();
                left = v => a(v) + b(v);
            }
            else if (Take("-"))
            {
                Node b = Product();
                left = v => a(v) - b(v);
            }
            else
            {
                return left;
            }
        }
    }

    private Node Product()
    {
        Node left = Unary();
        while (true)
        {
            Node a = left;
            if (Take("*"))
            {
                Node b = Unary();
                left = v => a(v) * b(v);
            }
            else if (Take("/"))
            {
                Node b = Unary();
                left = v => b(v) is var d && d == 0 ? throw new FormulaException("Công thức chia cho 0.") : a(v) / d;
            }
            else
            {
                return left;
            }
        }
    }

    private Node Unary()
    {
        bool negative = false;
        while (Take("-"))
        {
            negative = !negative;
        }

        Node value = Primary();
        return negative ? v => -value(v) : value;
    }

    private Node Primary()
    {
        Skip();
        if (Take("("))
        {
            Node inner = Or();
            return Take(")") ? inner : throw new FormulaException("Thiếu dấu đóng ngoặc.");
        }

        int start = _position;
        while (_position < _text.Length && (char.IsAsciiDigit(_text[_position]) || _text[_position] == '.'))
        {
            _position++;
        }

        if (_position > start)
        {
            string number = _text[start.._position];
            bool percent = Take("%");
            return decimal.TryParse(number, NumberStyles.AllowDecimalPoint, CultureInfo.InvariantCulture, out decimal value)
                ? _ => percent ? value / 100 : value
                : throw new FormulaException($"\"{number}\" không phải là số.");
        }

        string name = Name();
        if (name.Length == 0)
        {
            throw Unexpected();
        }

        if (Take("("))
        {
            return Function(name);
        }

        _names.Add(name);
        return v => v.TryGetValue(name, out decimal value) ? value : throw new FormulaException($"Không có biến {name}.");
    }

    private Node Function(string name)
    {
        List<Node> args = [];
        if (!Take(")"))
        {
            do
            {
                args.Add(Or());
            }
            while (Take(",") || Take(";"));
            if (!Take(")"))
            {
                throw new FormulaException($"Hàm {name} thiếu dấu đóng ngoặc.");
            }
        }

        Node[] a = [.. args];
        return (name, a.Length) switch
        {
            ("IF", 3) => v => a[0](v) != 0 ? a[1](v) : a[2](v),
            ("MIN", > 0) => v => a.Min(x => x(v)),
            ("MAX", > 0) => v => a.Max(x => x(v)),
            ("ABS", 1) => v => Math.Abs(a[0](v)),
            ("FLOOR", 1) => v => Math.Floor(a[0](v)),
            ("ROUND", 1) => v => Math.Round(a[0](v), 0, MidpointRounding.AwayFromZero),
            ("ROUND", 2) => v => Round(a[0](v), a[1](v)),
            ("IF" or "MIN" or "MAX" or "ABS" or "FLOOR" or "ROUND", _) => throw new FormulaException($"Hàm {name} thiếu hoặc thừa tham số."),
            _ => throw new FormulaException($"Không có hàm {name}."),
        };
    }

    /// <summary>Số chữ số âm thì làm tròn tới chục, trăm, nghìn: ROUND(x, -3).</summary>
    private static decimal Round(decimal value, decimal digits)
    {
        int d = (int)Math.Clamp(digits, -9, 9);
        if (d >= 0)
        {
            return Math.Round(value, d, MidpointRounding.AwayFromZero);
        }

        decimal unit = 1;
        for (int i = 0; i < -d; i++)
        {
            unit *= 10;
        }

        return Math.Round(value / unit, 0, MidpointRounding.AwayFromZero) * unit;
    }

    private string Name()
    {
        Skip();
        int start = _position;
        while (_position < _text.Length && (char.IsAsciiLetterOrDigit(_text[_position]) || _text[_position] == '_'))
        {
            _position++;
        }

        return _text[start.._position];
    }

    private bool Word(string word)
    {
        int start = _position;
        if (Name() == word)
        {
            return true;
        }

        _position = start;
        return false;
    }

    private bool Take(string sign)
    {
        Skip();
        if (string.CompareOrdinal(_text, _position, sign, 0, sign.Length) != 0)
        {
            return false;
        }

        _position += sign.Length;
        return true;
    }

    private void Skip()
    {
        while (_position < _text.Length && char.IsWhiteSpace(_text[_position]))
        {
            _position++;
        }
    }

    private FormulaException Unexpected()
        => new(_position < _text.Length ? $"Không hiểu ký tự \"{_text[_position]}\" ở vị trí {_position + 1}." : "Công thức chưa viết hết.");
}
