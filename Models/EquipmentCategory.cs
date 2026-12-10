using System.ComponentModel.DataAnnotations;

namespace PROJEKTAS.Models
{
    public class EquipmentCategory
    {
        public int Id { get; set; }

        [Required, MaxLength(100)]
        public string Name { get; set; } = string.Empty;
    }
}