using Autodesk.Revit.DB;
using Autodesk.Revit.DB.ExtensibleStorage;

namespace MEP_Hangers.Revit.ExtensibleStorage
{
    public static class SupportSchemaManager
    {
        private static readonly Guid SchemaGuid = new Guid("4A72044C-9781-4E14-802B-184EBF3872E0");

        public static Schema GetOrCreateSchema()
        {
            Schema schema = Schema.Lookup(SchemaGuid);
            if (schema != null) return schema;

            SchemaBuilder builder = new SchemaBuilder(SchemaGuid);
            builder.SetSchemaName("MEPHangerAssociation");
            builder.AddSimpleField("MepElementId", typeof(long));
            builder.AddSimpleField("SupportId", typeof(string));
            builder.AddSimpleField("CreationTimestamp", typeof(string));

            return builder.Finish();
        }

        public static void TagSupportInstance(FamilyInstance instance, ElementId mepElementId, string supportId)
        {
            try
            {
                Schema schema = GetOrCreateSchema();
                Entity entity = new Entity(schema);
                entity.Set("MepElementId", mepElementId.GetIdValue());
                entity.Set("SupportId", supportId);
                entity.Set("CreationTimestamp", DateTime.Now.ToString("o"));

                instance.SetEntity(entity);
            }
            catch
            {
                // Entity write failed
            }
        }
    }
}
