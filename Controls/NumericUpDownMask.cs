using System.ComponentModel;
using System.Windows.Forms;

namespace Torn5.Controls
{
	public class NumericUpDownMask : NumericUpDown
	{
		private string mask = "0.###";

		[Browsable(true)]
		[DefaultValue("0.###")]
		public string Mask
		{
			get
			{
				return mask;
			}
			set
			{
				mask = value;
				UpdateEditText();
			}
		}

		// https://stackoverflow.com/questions/18619806/decimal-places-in-numericupdown-control
		protected override void UpdateEditText()
		{
			if (string.IsNullOrEmpty(mask))
				Text = Value.ToString("0." + new string('#', DecimalPlaces));
			else
				Text = Value.ToString(mask);
		}
	}
}
