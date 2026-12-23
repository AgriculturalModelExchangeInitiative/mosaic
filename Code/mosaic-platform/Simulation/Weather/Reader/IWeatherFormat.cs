using Mosaic.Simulation.Reader;
using System;
using System.Collections;
using System.Collections.Generic;

namespace Mosaic.Simulation.Reader
{
  public interface IWeatherFormat : IList<WeatherFormatID>, ICollection<WeatherFormatID>, IEnumerable<WeatherFormatID>, IEnumerable, IEquatable<IWeatherFormat>
  {
  }
}
