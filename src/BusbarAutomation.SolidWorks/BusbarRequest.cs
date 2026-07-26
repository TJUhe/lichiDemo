using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace BusbarAutomation.SolidWorks
{
    [DataContract]
    internal sealed class BusbarRequest
    {
        [DataMember(Name = "name", IsRequired = false)]
        public string Name { get; set; }

        [DataMember(Name = "widthMm", IsRequired = false, EmitDefaultValue = false)]
        public double? WidthMm { get; set; }

        [DataMember(Name = "thicknessMm", IsRequired = false, EmitDefaultValue = false)]
        public double? ThicknessMm { get; set; }

        [DataMember(Name = "centerlineRadiusMm", IsRequired = false, EmitDefaultValue = false)]
        public double? CenterlineRadiusMm { get; set; }

        [DataMember(Name = "bendCenterlineRadiiMm", IsRequired = false, EmitDefaultValue = false)]
        public List<double> BendCenterlineRadiiMm { get; set; }

        [DataMember(Name = "innerBendRadiusMm", IsRequired = false, EmitDefaultValue = false)]
        public double? InnerBendRadiusMm { get; set; }

        [DataMember(Name = "routeClassification", IsRequired = false, EmitDefaultValue = false)]
        public string RouteClassification { get; set; }

        [DataMember(Name = "bendKinds", IsRequired = false, EmitDefaultValue = false)]
        public List<string> BendKinds { get; set; }

        [DataMember(Name = "startWideFaceNormal", IsRequired = false, EmitDefaultValue = false)]
        public VectorRequest StartWideFaceNormal { get; set; }

        [DataMember(Name = "pointsMm", IsRequired = true)]
        public List<PointRequest> PointsMm { get; set; }

        public static BusbarRequest Load(string path)
        {
            if (!File.Exists(path))
            {
                throw new FileNotFoundException("Input JSON was not found.", path);
            }

            var serializer = new DataContractJsonSerializer(typeof(BusbarRequest));
            using (var stream = File.OpenRead(path))
            {
                var request = serializer.ReadObject(stream) as BusbarRequest;
                if (request == null)
                {
                    throw new SerializationException("Input JSON did not contain a busbar request.");
                }

                return request;
            }
        }

        public void Save(string path)
        {
            var serializer = new DataContractJsonSerializer(
                typeof(BusbarRequest),
                new DataContractJsonSerializerSettings { UseSimpleDictionaryFormat = true });
            using (var stream = File.Create(path))
            using (var writer = JsonReaderWriterFactory.CreateJsonWriter(
                stream,
                Encoding.UTF8,
                ownsStream: false,
                indent: true,
                indentChars: "  "))
            {
                serializer.WriteObject(writer, this);
                writer.Flush();
            }
        }
    }

    [DataContract]
    internal sealed class PointRequest
    {
        [DataMember(Name = "x", IsRequired = true)]
        public double X { get; set; }

        [DataMember(Name = "y", IsRequired = true)]
        public double Y { get; set; }

        [DataMember(Name = "z", IsRequired = true)]
        public double Z { get; set; }
    }

    [DataContract]
    internal sealed class VectorRequest
    {
        [DataMember(Name = "x", IsRequired = true)]
        public double X { get; set; }

        [DataMember(Name = "y", IsRequired = true)]
        public double Y { get; set; }

        [DataMember(Name = "z", IsRequired = true)]
        public double Z { get; set; }
    }
}
