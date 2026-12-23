using System.Collections.Generic;

namespace Mosaic.Simulation.Reader
{
  public interface IWeatherInput
  {
    IWeatherFormat Format { get; set; }

    IList<string> Files { get; set; }

    int MaxConsecutiveMissingValuesAllowed { get; set; }
  }
}
