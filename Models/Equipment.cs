namespace PROJEKTAS.Models
{
    public class Equipment
    {
        public int Id { get; set; }
        public string Name { get; set; } = null!;
        public string InventoryNumber { get; set; } = null!;
        public string Description { get; set; } = null!;
        public int CategoryId {  get; set; }
    }
}
