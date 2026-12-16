using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;

namespace SavoniusRotor
{
    // Naming and export metadata for the SolidWorks objects this builder creates.
    // CFD boundaries and fluid zones are reported as unavailable until those
    // geometries are actually modeled and mapped.
    internal sealed class CFDNamingManager
    {
        internal const string Standard = "SW-CFD-NAMING-V1.0";
        readonly List<CFDManifestObject> objects = new List<CFDManifestObject>();
        readonly List<string> errors = new List<string>();
        readonly List<string> warnings = new List<string>();
        readonly HashSet<string> identities = new HashSet<string>(StringComparer.Ordinal);
        GeometryValidationReport geometryReport;

        internal static string GenerateName(string role, int index = 0)
        {
            string value = (role ?? "").ToUpperInvariant();
            var result = new StringBuilder();
            bool underscore = false;
            foreach (char ch in value)
            {
                if (ch >= 'A' && ch <= 'Z' || ch >= '0' && ch <= '9')
                {
                    result.Append(ch);
                    underscore = false;
                }
                else if (!underscore && result.Length > 0)
                {
                    result.Append('_');
                    underscore = true;
                }
            }
            string name = result.ToString().Trim('_');
            if (name.Length == 0 || !(name[0] >= 'A' && name[0] <= 'Z'))
                throw new ArgumentException("A semantic name must start with an English letter.", "role");
            return index > 0 ? name + "_" + index.ToString("00", CultureInfo.InvariantCulture) : name;
        }

        internal static bool IsValidName(string name)
        {
            if (String.IsNullOrEmpty(name) || name[0] < 'A' || name[0] > 'Z') return false;
            foreach (char ch in name)
                if (!(ch >= 'A' && ch <= 'Z' || ch >= '0' && ch <= '9' || ch == '_')) return false;
            return true;
        }

        internal void Add(string category, string name, string parent, string status, string identity)
        {
            if (!IsValidName(name)) errors.Add("Invalid " + category + " name: " + name);
            string key = category + "|" + (parent ?? "") + "|" + name;
            if (!identities.Add(key)) errors.Add("Duplicate " + category + " name in scope: " + name);
            objects.Add(new CFDManifestObject { Category = category, Name = name, Parent = parent,
                Status = status, Identity = identity });
        }

        internal void AddWarning(string warning) { warnings.Add(warning); }
        internal void SetGeometryReport(GeometryValidationReport report) { geometryReport = report; }
        internal string ValidationStatus
        {
            get
            {
                if (errors.Count > 0) return "FAILED";
                return geometryReport == null ? "NOT_RUN" : geometryReport.FinalStatus;
            }
        }

        internal void WriteManifest(string path, string exportFile, Config config)
        {
            var json = new StringBuilder();
            double rotorRadius = Math.Max(config.BottomDia, config.TopDia) / 2.0;
            // CFD part: Y = 0 is the channel floor. Rotor part: Y = 0 is the rotor bottom face.
            double yBottom = config.FluidGeometryBuilt ? config.BottomClearance : 0;
            double yTop = yBottom + config.BottomT + config.Height + config.TopT;
            json.AppendLine("{");
            json.AppendLine("  \"standard\": " + Quote(Standard) + ",");
            json.AppendLine("  \"assembly\": \"NOT_CREATED_PART_DOCUMENT\",");
            json.AppendLine("  \"build_scope\": " + Quote(config.BuildScope) + ",");
            json.AppendLine("  \"model_configuration\": " + Quote(config.ModelConfiguration) + ",");
            json.AppendLine("  \"scope\": " + Quote(config.FluidGeometryBuilt ? "ROTOR_AND_FLUID_SOLID_EXPORT" : "ROTOR_SOLID_EXPORT_ONLY") + ",");
            json.AppendLine("  \"export_file\": " + Quote(Path.GetFileName(exportFile)) + ",");
            json.AppendLine("  \"units\": \"mm\",");
            json.AppendLine("  \"coordinate_convention\": {\"flow_direction\": \"+X\", \"vertical_top\": \"+Y\", \"rotor_axis\": \"+Y\", \"horizontal_plane\": \"XZ\", \"rotor_center_xz\": [0, 0], \"left_side\": \"+Z when facing +X with +Y up\", \"y_origin\": \"CHANNEL_FLOOR in the CFD part, ROTOR_BOTTOM_FACE in the rotor part\"},");
            json.AppendLine("  \"domain_plan\": {");
            json.AppendLine("    \"status\": " + Quote(config.FluidGeometryBuilt ? "SOLID_BODIES_BUILT_ANSYS_MAPPINGS_PENDING" : "PREVIEW_ONLY_NOT_BUILT") + ",");
            bool hasZonePlan = config.BuildScope == "FULL_CFD_DOMAIN";
            bool hasWaterLevel = config.ModelConfiguration == "TWO_PHASE_WATER_AIR_VOF";
            json.AppendLine("    \"channel_mm\": {\"x_min\": " + N(-rotorRadius - config.UpstreamClearance) + ", \"x_max\": " + N(rotorRadius + config.DownstreamClearance) +
                ", \"y_min\": " + N(yBottom - config.BottomClearance) + ", \"y_max\": " + N(yTop + config.TopClearance) +
                ", \"z_min\": " + N(-rotorRadius - config.RightClearance) + ", \"z_max\": " + N(rotorRadius + config.LeftClearance) + "}" +
                (hasZonePlan || hasWaterLevel ? "," : ""));
            if (hasZonePlan)
                json.AppendLine("    \"rotating_zone_mm\": {\"radius\": " + N(rotorRadius + config.RotatingRadialClearance) +
                    ", \"axis\": \"+Y\", \"y_min\": " + N(yBottom - config.RotatingAxialClearance) + ", \"y_max\": " + N(yTop + config.RotatingAxialClearance) + "}" +
                    (hasWaterLevel ? "," : ""));
            if (hasWaterLevel)
                json.AppendLine("    \"initial_water_level_y\": " + N(yBottom - config.BottomClearance + config.WaterDepth));
            json.AppendLine("  },");
            json.AppendLine("  \"objects\": [");
            for (int i = 0; i < objects.Count; i++)
            {
                CFDManifestObject item = objects[i];
                json.Append("    {\"category\": ").Append(Quote(item.Category))
                    .Append(", \"logical_name\": ").Append(Quote(item.Name));
                if (!String.IsNullOrEmpty(item.Parent)) json.Append(", \"parent\": ").Append(Quote(item.Parent));
                if (!String.IsNullOrEmpty(item.Identity)) json.Append(", \"source_identity\": ").Append(Quote(item.Identity));
                json.Append(", \"mapping_status\": ").Append(Quote(item.Status)).Append("}");
                json.AppendLine(i + 1 == objects.Count ? "" : ",");
            }
            json.AppendLine("  ],");
            json.AppendLine("  \"validation\": {");
            json.AppendLine("    \"status\": " + Quote(ValidationStatus) + ",");
            json.AppendLine("    \"errors\": " + StringArray(errors) + ",");
            json.AppendLine("    \"warnings\": " + StringArray(warnings) + ",");
            json.AppendLine("    \"ansys_mesh_status\": \"NOT_RUN\",");
            json.AppendLine("    \"checks\": " + ValidationChecksJson(geometryReport));
            json.AppendLine("  }");
            json.AppendLine("}");
            File.WriteAllText(path, json.ToString(), new UTF8Encoding(false));
        }

        static string StringArray(List<string> values)
        {
            var result = new StringBuilder("[");
            for (int i = 0; i < values.Count; i++)
            {
                if (i > 0) result.Append(", ");
                result.Append(Quote(values[i]));
            }
            return result.Append(']').ToString();
        }

        static string ValidationChecksJson(GeometryValidationReport report)
        {
            if (report == null) return "[]";
            var result = new StringBuilder("[");
            for (int i = 0; i < report.Checks.Count; i++)
            {
                GeometryValidationCheck check = report.Checks[i];
                if (i > 0) result.Append(", ");
                result.Append("{\"name\": ").Append(Quote(check.Name))
                    .Append(", \"status\": ").Append(Quote(check.Status))
                    .Append(", \"critical\": ").Append(check.Critical ? "true" : "false")
                    .Append(", \"detail\": ").Append(Quote(check.Detail)).Append('}');
            }
            return result.Append(']').ToString();
        }

        static string N(double value) { return value.ToString("0.###", CultureInfo.InvariantCulture); }

        static string Quote(string value)
        {
            var result = new StringBuilder("\"");
            foreach (char ch in value ?? "")
            {
                switch (ch)
                {
                    case '"': result.Append("\\\""); break;
                    case '\\': result.Append("\\\\"); break;
                    case '\n': result.Append("\\n"); break;
                    case '\r': result.Append("\\r"); break;
                    case '\t': result.Append("\\t"); break;
                    default: if (ch < 32) result.Append("\\u" + ((int)ch).ToString("x4")); else result.Append(ch); break;
                }
            }
            return result.Append('"').ToString();
        }

        sealed class CFDManifestObject
        {
            internal string Category, Name, Parent, Status, Identity;
        }
    }
}
