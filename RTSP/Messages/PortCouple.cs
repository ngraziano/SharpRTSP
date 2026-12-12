namespace Rtsp.Messages;

using System;
using System.Globalization;

/// <summary>
/// Describe a couple of port used to transfer video and command.
/// </summary>
public class PortCouple
{
    /// <summary>
    /// Gets or sets the first port number.
    /// </summary>
    /// <value>The first port.</value>
    public int First { get; set; }
    /// <summary>
    /// Gets or sets the second port number.
    /// </summary>
    /// <remarks>If not present the value is 0</remarks>
    /// <value>The second port.</value>
    public int Second { get; set; }

    /// <summary>
    /// Initializes a new instance of the <see cref="PortCouple"/> class.
    /// </summary>
    public PortCouple()
    { }
    /// <summary>
    /// Initializes a new instance of the <see cref="PortCouple"/> class.
    /// </summary>
    /// <param name="first">The first port.</param>
    public PortCouple(int first)
    {
        First = first;
        Second = 0;
    }
    /// <summary>
    /// Initializes a new instance of the <see cref="PortCouple"/> class.
    /// </summary>
    /// <param name="first">The first port.</param>
    /// <param name="second">The second port.</param>
    public PortCouple(int first, int second)
    {
        First = first;
        Second = second;
    }

    /// <summary>
    /// Gets a value indicating whether this instance has second port.
    /// </summary>
    /// <value>
    /// 	<see langword="true"/> if this instance has second port; otherwise, <see langword="false"/>.
    /// </value>
    public bool IsSecondPortPresent => Second != 0;

    /// <summary>
    /// Parses the int values of port.
    /// </summary>
    /// <param name="stringValue">A string value.</param>
    /// <returns>The port couple</returns>
    /// <exception cref="ArgumentNullException"><paramref name="stringValue"/> is <see langword="null"/>.</exception>
    public static PortCouple Parse(string stringValue)
    {
        ArgumentNullException.ThrowIfNull(stringValue);

        var valuesSpan = stringValue.AsSpan();
        // a third part to take garbage if there is more than two values and ignore it
        Span<Range> parts = stackalloc Range[3];
        var values = valuesSpan.Split(parts, '-');

        _ = int.TryParse(valuesSpan[parts[0]], NumberStyles.Integer, CultureInfo.InvariantCulture, out int tempValue);
        PortCouple result = new(tempValue);

        tempValue = 0;
        if (values > 1)
        {
            _ = int.TryParse(valuesSpan[parts[1]], NumberStyles.Integer, CultureInfo.InvariantCulture, out tempValue);

            // this check is needed because some Hanwha's nvr returns a 1-1 as interleaved string, resulting in a 1-1 port couple
            // will set up ports as 1-0
            if (tempValue == result.First) { tempValue = 0; }
        }

        result.Second = tempValue;

        return result;
    }

    /// <summary>
    /// Returns a <see cref="string"/> that represents this instance.
    /// </summary>
    /// <returns>
    /// A <see cref="string"/> that represents this instance.
    /// </returns>
    public override string ToString()
    {
        return IsSecondPortPresent ? string.Create(CultureInfo.InvariantCulture, $"{First}-{Second}") : First.ToString(CultureInfo.InvariantCulture);
    }
}