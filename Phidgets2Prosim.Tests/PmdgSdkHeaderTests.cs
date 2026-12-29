using System;
using System.Linq;
using Xunit;

namespace Phidgets2Prosim.Tests
{
    public class PmdgSdkHeaderTests
    {
        // A small made-up header in the style of the ones PMDG installs
        internal const string Header = @"
#ifndef PMDG_XX_SDK_H
#define PMDG_XX_DATA_NAME ""PMDG_XX_Data""
#define PMDG_XX_DATA_ID			0x4E473331
#define PMDG_XX_DATA_DEFINITION	0x4E473332
#define PMDG_XX_CONTROL_NAME ""PMDG_XX_Control""

struct PMDG_XX_Data
{
	// Electric
	bool			ELEC_annunBAT_DISCHARGE;
	unsigned char	ELEC_BatSelector;					// 0: OFF  1: BAT  2: ON
	unsigned short	ELEC_Volts[2];						// left / right
	bool			ELEC_BusPowered[3];					// powered:
														// DC HOT BATT	0
	float			APU_Needle;							// Value
	char			ELEC_Display[13];
	int				ICE_TestSw;							// 0: OVHT  1: Neutral  2: PWR TEST
	bool			ENG_StartValve;						// true: valve open
	short			FMC_LandingAltitude;
	unsigned char	reserved[255];
};

#ifndef THIRD_PARTY_EVENT_ID_MIN
#define THIRD_PARTY_EVENT_ID_MIN        		0x00011000		// equals to 69632
#endif
#define EVT_OH_BAT		(THIRD_PARTY_EVENT_ID_MIN + 1)	// 01 - BATTERY Switch
#define EVT_OH_LIGHTS_TAXI		(THIRD_PARTY_EVENT_ID_MIN + 117)
#define EVT_OH_FIRST		EVT_OH_BAT
#define EVT_EFB_START		(THIRD_PARTY_EVENT_ID_MIN + 1700)
#define EVT_EFB_L_MENU		(EVT_EFB_START + 4)
#define MOUSE_FLAG_LEFTSINGLE    0x20000000
";

        internal static PmdgSdkHeader Parsed() => PmdgSdkHeader.Parse(Header);

        internal static byte[] Block(params (string field, double value)[] values)
        {
            var h = Parsed();
            var d = new byte[h.DataSize];
            foreach (var v in values)
            {
                var f = h.Fields.Single(x => x.Name == v.field);
                byte[] b = f.Type == "float" ? BitConverter.GetBytes((float)v.value)
                         : f.Type.EndsWith("short") ? BitConverter.GetBytes((ushort)(short)v.value)
                         : f.Type.EndsWith("int") ? BitConverter.GetBytes((int)v.value) : new[] { (byte)v.value };
                b.CopyTo(d, f.Offset);
            }
            return d;
        }

        [Fact]
        public void Reads_the_data_area()
        {
            var h = Parsed();
            Assert.Equal("PMDG_XX_Data", h.DataName);
            Assert.Equal(0x4E473331u, h.DataId);
            Assert.Equal(0x4E473332u, h.DataDefinitionId);
        }

        [Theory]
        [InlineData("ELEC_annunBAT_DISCHARGE", 0)]
        [InlineData("ELEC_BatSelector", 1)]
        [InlineData("ELEC_Volts[0]", 2)]
        [InlineData("ELEC_Volts[1]", 4)]
        [InlineData("ELEC_BusPowered[2]", 8)]
        [InlineData("APU_Needle", 12)]
        [InlineData("ICE_TestSw", 32)]          // 16 + 13 = 29, at the next multiple of 4
        [InlineData("ENG_StartValve", 36)]
        [InlineData("FMC_LandingAltitude", 38)]
        public void Places_members_as_the_compiler_does(string name, int offset) =>
            Assert.Equal(offset, Parsed().Fields.Single(f => f.Name == name).Offset);

        [Fact]
        public void Texts_and_reserved_space_take_room_but_are_not_offered()
        {
            var h = Parsed();
            Assert.Equal(296, h.DataSize);      // 40 + 255 = 295, a multiple of 4
            Assert.DoesNotContain(h.Fields, f => f.Name.StartsWith("ELEC_Display") || f.Name.StartsWith("reserved"));
        }

        [Fact]
        public void Reads_values_of_every_type()
        {
            var d = Block(("ELEC_BatSelector", 2), ("ELEC_Volts[1]", 28), ("APU_Needle", 1.5), ("ICE_TestSw", 1), ("FMC_LandingAltitude", -32767));
            double Get(string n) => Parsed().Fields.Single(f => f.Name == n).Read(d);
            Assert.Equal(2, Get("ELEC_BatSelector"));
            Assert.Equal(28, Get("ELEC_Volts[1]"));
            Assert.Equal(0, Get("ELEC_Volts[0]"));
            Assert.Equal(1.5, Get("APU_Needle"));
            Assert.Equal(1, Get("ICE_TestSw"));
            Assert.Equal(-32767, Get("FMC_LandingAltitude"));
        }

        [Fact]
        public void Reads_the_events()
        {
            var e = Parsed().Events;
            Assert.Equal(69633u, e.Single(x => x.Name == "EVT_OH_BAT").Id);
            Assert.Equal(69632u + 1704, e.Single(x => x.Name == "EVT_EFB_L_MENU").Id);
            Assert.DoesNotContain(e, x => x.Name == "EVT_OH_FIRST");     // another name for the first of a range
        }

        [Theory]
        [InlineData("ELEC_BatSelector", "0:OFF|1:BAT|2:ON")]
        [InlineData("ICE_TestSw", "0:OVHT|1:Neutral|2:PWR TEST")]
        [InlineData("ENG_StartValve", "0:not valve open|1:valve open")]
        [InlineData("ELEC_annunBAT_DISCHARGE", "0:off|1:on")]
        [InlineData("APU_Needle", "")]
        public void Finds_what_the_values_mean(string name, string labels) =>
            Assert.Equal(labels, string.Join("|", AircraftCatalog.LabelsOf(Parsed().Fields.Single(f => f.Name == name)).OrderBy(l => l.Key).Select(l => l.Key + ":" + l.Value)));

        [Theory]
        [InlineData("// 0=OFF  1=AUTO  2=HIGH", "0:OFF|1:AUTO|2:HIGH")]
        [InlineData("// true: ARM  false: OFF", "0:OFF|1:ARM")]
        [InlineData("// 0: STBY PWR  1: BAT BUS ... 7: TEST", "0:STBY PWR|1:BAT BUS|7:TEST")]
        [InlineData("// 0: BOTH ON 1  1: NORMAL  2: BOTH ON 2", "0:BOTH ON 1|1:NORMAL|2:BOTH ON 2")]
        [InlineData("// 0: PARK  1: INT  2: LOW  3:HIGH", "0:PARK|1:INT|2:LOW|3:HIGH")]
        [InlineData("// Position 0...150", "")]
        public void Understands_the_ways_values_are_written(string comment, string labels) =>
            Assert.Equal(labels, string.Join("|", AircraftCatalog.LabelsOf(new PmdgField { Type = "unsigned char", Description = comment.Substring(3) }).OrderBy(l => l.Key).Select(l => l.Key + ":" + l.Value)));

        [Theory]
        [InlineData("")]
        [InlineData("#define FOO 1")]
        [InlineData("#define PMDG_XX_DATA_NAME \"x\"\n#define PMDG_XX_DATA_ID 1\n#define PMDG_XX_DATA_DEFINITION 2\n")]
        [InlineData("#define PMDG_XX_DATA_NAME \"x\"\n#define PMDG_XX_DATA_ID 1\n#define PMDG_XX_DATA_DEFINITION 2\nstruct PMDG_XX_Data\n{\n\tCString Name;\n};\n")]
        [InlineData("#define PMDG_XX_DATA_NAME \"x\"\n#define PMDG_XX_DATA_ID 1\n#define PMDG_XX_DATA_DEFINITION 2\nstruct PMDG_XX_Data\n{\n\tbool A;\n")]
        public void Refuses_what_it_cannot_lay_out(string text) => Assert.Throws<FormatException>(() => PmdgSdkHeader.Parse(text));
    }
}
