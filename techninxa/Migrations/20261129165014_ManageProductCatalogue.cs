using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace techninxa.Migrations
{
    /// <inheritdoc />
    public partial class ManageProductCatalogue : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CatalogueProducts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "int", nullable: false)
                        .Annotation("SqlServer:Identity", "1, 1"),
                    SourceNumber = table.Column<int>(type: "int", nullable: true),
                    Slug = table.Column<string>(type: "nvarchar(160)", maxLength: 160, nullable: false),
                    Title = table.Column<string>(type: "nvarchar(150)", maxLength: 150, nullable: false),
                    Family = table.Column<string>(type: "nvarchar(80)", maxLength: 80, nullable: false),
                    Description = table.Column<string>(type: "nvarchar(1000)", maxLength: 1000, nullable: false),
                    ProductTypes = table.Column<string>(type: "nvarchar(4000)", maxLength: 4000, nullable: false),
                    BrandNames = table.Column<string>(type: "nvarchar(2000)", maxLength: 2000, nullable: true),
                    ImageUrl = table.Column<string>(type: "nvarchar(500)", maxLength: 500, nullable: true),
                    Version = table.Column<byte[]>(type: "rowversion", rowVersion: true, nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CatalogueProducts", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CatalogueProducts_Slug",
                table: "CatalogueProducts",
                column: "Slug",
                unique: true);

            // Preserve the original public URLs and photo references on both fresh and existing databases.
            migrationBuilder.InsertData(
                table: "CatalogueProducts",
                columns: new[] { "SourceNumber", "Slug", "Title", "Family", "Description", "ProductTypes", "BrandNames" },
                values: new object[,]
                {
                    { 1, "industrial-networking", "Industrial Networking", "Networking & Connectivity", "Reliable industrial data communication in demanding environments.", "Industrial Ethernet switches\nManaged and unmanaged switches\nFiber media converters\nIndustrial routers", "Siemens\nSchneider Electric\nMOXA\nTeltonika" },
                    { 2, "industrial-instrumentation", "Industrial Instrumentation", "Automation & Instrumentation", "Instruments and sensors for process measurement and monitoring.", "Pressure sensors\nTemperature sensors\nFlow meters\nLevel sensors\nTransmitters", null },
                    { 3, "industrial-automation", "Industrial Automation", "Automation & Instrumentation", "Automation components for machine and process control.", "PLC systems\nHMI displays\nVariable frequency drives\nServo motors & drives\nIndustrial sensors", "Siemens\nABB\nSchneider Electric\nSICK" },
                    { 4, "electrical-distribution", "Electrical Distribution", "Electrical & Power", "Industrial electrical distribution and protection equipment.", "MCCBs\nMCBs\nContactors\nOverload relays\nAir circuit breakers\nDistribution panels", "Schneider Electric\nABB\nSiemens" },
                    { 5, "industrial-safety-security", "Industrial Safety & Security", "Safety & Security", "Detection, emergency and monitoring equipment for facilities.", "Fire alarm systems\nSmoke detectors\nBeam detectors\nEmergency exit systems\nCCTV surveillance\nAccess control", "Honeywell\nSchneider Electric\nHikvision\nDahua" },
                    { 6, "power-backup-solutions", "Power & Backup Solutions", "Electrical & Power", "Power protection and continuity components for operations.", "UPS systems\nBattery banks\nAutomatic voltage regulators\nSolar inverters\nPower supplies", "ABB\nSchneider Electric\nAPC" },
                    { 7, "patch-cords", "Patch Cords", "Networking & Connectivity", "Copper and fiber patch connections for network infrastructure.", "CAT6 UTP patch cord\nCAT6A UTP patch cord\nCAT6A STP patch cord\nFiber optic patch cord\nCAT7 SSTP patch cord", null },
                    { 8, "structured-cabling-solutions", "Structured Cabling Solutions", "Networking & Connectivity", "Physical network infrastructure for dependable connectivity.", "Cat5e/Cat6/Cat6A/Cat7 copper cabling\nSinglemode/multimode fiber cabling\nNetwork racks\nCable management\nNetwork testing tools", null },
                    { 9, "faceplates-surface-boxes", "Faceplates & Surface Boxes", "Networking & Connectivity", "Outlet and wall termination accessories.", "1/2/4-port faceplates\nSurface mount boxes\nBack boxes", null },
                    { 10, "industrial-plug-sockets", "Industrial Plug & Sockets", "Electrical & Power", "Industrial connections for demanding power environments.", "IEC 60309 plugs\nIEC 60309 sockets\nMobile connectors\nAppliance inlets", null },
                    { 11, "switches-isolators", "Switches & Isolators", "Electrical & Power", "Manual switching and disconnection equipment.", "Cam switches\nRotary isolators\nChangeover switches\nLoad break switches", null },
                    { 12, "modular-jacks-keystone-jacks", "Modular Jacks (Keystone Jacks)", "Networking & Connectivity", "Modular copper network termination components.", "CAT3 keystone jacks\nCAT5E keystone jacks\nCAT6A keystone jacks\nShielded CAT6A keystone jacks\nCAT7 keystone jacks", null },
                    { 13, "connectors-plugs", "Connectors & Plugs", "Networking & Connectivity", "Copper and fiber connection accessories.", "RJ45 plugs\nRJ45 boots\nRJ45 inline couplers\nKeystone couplers\nFiber connectors", null },
                    { 14, "terminal-blocks-connectors", "Terminal Blocks & Connectors", "Electrical & Power", "Industrial wiring termination and distribution components.", "Screw terminal blocks\nSpring terminal blocks\nDistribution blocks\nFerrules", null },
                    { 15, "cable-management-solutions", "Cable Management Solutions", "Industrial Infrastructure", "Cable routing, protection and identification products.", "Cable trays\nCable ducts\nCable ties\nCable markers", null },
                    { 16, "cable-glands-accessories", "Cable Glands & Accessories", "Industrial Infrastructure", "Cable entry, retention and protection components.", "Nylon cable glands\nBrass cable glands\nMetal cable glands\nSpiral cable wrap", null },
                    { 17, "circuit-breakers-protection-devices", "Circuit Breakers & Protection Devices", "Electrical & Power", "Circuit interruption, isolation and protective switching products.", "MCBs\nMCCBs\nACBs\nRCCBs/RCBOs\nIsolators & switches", "ABB\nSchneider Electric\nSiemens\nCHINT" },
                    { 18, "networking-accessories", "Networking Accessories", "Networking & Connectivity", "Cabling connectors, termination accessories and network testing tools.", "RJ45 connectors\nKeystone jacks\nFaceplates\nPatch cords\nCable management\nTools & testers", "UGREEN\nD-Link\nPanduit\nShenzhen" },
                    { 19, "industrial-ethernet-switches", "Industrial Ethernet Switches", "Networking & Connectivity", "Managed and unmanaged industrial Ethernet switching.", "Fast Ethernet/Gigabit/10GbE options\nPoE/PoE+/PoE++ options\nDIN rail mounting\nRedundant power inputs", "MOXA\nD-Link\nPanduit\nShenzhen" },
                    { 20, "plc-hmi-scada-solutions", "PLC, HMI & SCADA Solutions", "Automation & Instrumentation", "Industrial controllers, operator interfaces and supervisory monitoring software.", "PLC controllers\nHMI displays\nSCADA software", "Siemens\nABB\nSchneider Electric\nDelta\nWeintek" },
                    { 21, "vfd-servo-systems", "VFD & Servo Systems", "Automation & Instrumentation", "Variable-frequency drives and precision motion control.", "AC drives\nServo drives\nServo motors\nMotion control components", "ABB\nSchneider Electric\nDelta\nINVT" },
                    { 22, "industrial-sensors", "Industrial Sensors", "Automation & Instrumentation", "Sensor technologies for monitoring, automation and safety.", "Proximity sensors\nPhotoelectric sensors\nPressure sensors\nTemperature sensors\nLevel sensors\nFlow sensors", "SICK\nOMRON\nAutonics\nPepperl+Fuchs" },
                    { 23, "cctv-surveillance-systems", "CCTV & Surveillance Systems", "Safety & Security", "Video surveillance equipment for industrial and commercial sites.", "IP cameras\nPTZ cameras\nNetwork video recorders\nVideo management software\nAccessories", "Hikvision\nDahua\nUNV" },
                    { 24, "access-control-solutions", "Access Control Solutions", "Safety & Security", "Electronic access management and door security components.", "Access controllers\nCard/RFID readers\nBiometric devices\nElectromagnetic locks\nExit switches & accessories", "ZKTeco\nHikvision\nSuprema\nDahua" },
                    { 25, "fire-alarm-systems", "Fire Alarm Systems", "Safety & Security", "Fire detection and alarm control equipment.", "Fire alarm control panels\nSmoke detectors\nHeat detectors\nManual call points\nSounders & beacons\nAccessories", "Hochiki\nNotifier by Honeywell\nGST\nApollo" },
                    { 26, "patch-panels-accessories", "Patch Panels & Accessories", "Networking & Connectivity", "Structured cabling termination and distribution hardware.", "Cat5e/Cat6/Cat6A/Cat7 panels\n24/48-port patch panels\nKeystone punch-downs\nCable managers", "Panduit\nD-Link\nUGREEN" },
                    { 27, "fiber-optic-cables-odf", "Fiber Optic Cables & ODF", "Networking & Connectivity", "Fiber backbone cable and optical distribution components.", "Singlemode/multimode cable\nIndoor/outdoor fiber cable\nODF racks & boxes\nFiber pigtails & patch cords\nAdapters & accessories", "Shenzhen\nPanduit\nD-Link" },
                    { 28, "industrial-ups-systems", "Industrial UPS Systems", "Electrical & Power", "Uninterruptible power systems for critical equipment.", "Online/double conversion UPS\nRack/tower/modular units\nBattery management\nSNMP/monitoring options", "ABB\nCyberPower\nAPC\nDelta" },
                    { 29, "power-supplies-smps", "Power Supplies & SMPS", "Electrical & Power", "Industrial DC conversion and power supply units.", "DIN rail power supplies\nIndustrial SMPS\nDC-DC converters\nRedundant power supplies", "Mean Well\nDelta\nSchneider Electric\nABB" },
                    { 30, "mcc-panels-control-centers", "MCC Panels & Control Centers", "Electrical & Power", "Power distribution and motor control panels.", "MCC panels\nPCC panels\nAPFC panels\nDistribution boards\nCustom-built solutions", "ABB\nSchneider Electric\nSiemens\nEaton" },
                    { 31, "cable-trays-cable-ladders", "Cable Trays & Cable Ladders", "Industrial Infrastructure", "Support systems for power and control cables.", "GI/powder-coated cable trays\nCable ladders\nRaceways & accessories\nHangers, supports & fittings", "Panduit\nABB\nLegrand\nKATKO" },
                    { 32, "earthing-lightning-protection", "Earthing & Lightning Protection", "Industrial Infrastructure", "Electrical grounding and surge/lightning protection products.", "Copper bonded rods\nGI earthing electrodes\nEarthing strips & clamps\nLightning arrestors (SPD)\nEarthing accessories", "KATKO\nABB\nSchneider Electric\nLegrand" },
                    { 33, "industrial-lighting-fixtures", "Industrial Lighting Fixtures", "Industrial Infrastructure", "Lighting for industrial areas.", "LED high bay lights\nLED flood lights\nLED tube/batten lights\nExplosion-proof lights\nBulkhead & wall glass fittings", "Philips\nSchneider Electric\nChalmit\nRosenberg" },
                    { 34, "industrial-fans-ventilation", "Industrial Fans & Ventilation", "Industrial Infrastructure", "Industrial air movement and ventilation components.", "Axial fans\nCentrifugal fans\nRoof extractors\nVentilation systems\nAccessories", "Rosenberg\nSystemair\nVentis\nKATKO" },
                    { 35, "junction-boxes-enclosures", "Junction Boxes & Enclosures", "Industrial Infrastructure", "Protective housings for industrial connections and control.", "GI/stainless steel enclosures\nIP65/IP66 junction boxes\nControl boxes\nTerminal boxes\nCustom enclosures", "Schneider Electric\nABB\nKATKO\nRosenberg" },
                    { 36, "push-buttons-pilot-lamps", "Push Buttons & Pilot Lamps", "Automation & Instrumentation", "Industrial operator controls and indication devices.", "Push buttons\nPilot lamps\nSelector switches\nEmergency stop\nControl stations", "Schneider Electric\nABB\nSiemens\nIDEC" },
                    { 37, "relays-timers", "Relays & Timers", "Automation & Instrumentation", "Relay and timing components for industrial control.", "Intermediate relays\nPower relays\nTime delay relays\nLightning relays\nSocket bases", "Schneider Electric\nABB\nOMRON\nSiemens" },
                    { 38, "contactors-overload-relays", "Contactors & Overload Relays", "Electrical & Power", "Motor switching and protection components.", "AC/DC contactors\nOverload relays\nThermal relays\nAuxiliary contact blocks\nAccessories", "ABB\nSchneider Electric\nSiemens\nCHINT" },
                });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CatalogueProducts");
        }
    }
}
