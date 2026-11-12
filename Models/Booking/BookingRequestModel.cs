using System;
using System.Collections.Generic;
using System.ComponentModel.DataAnnotations;

namespace Models.Booking
{
    public class BookingRequestModel
    {
        [Required]
        public int ScheduleId { get; set; }

        [Required]
        [Range(0.01, double.MaxValue)]
        public decimal TotalAmount { get; set; }

        public List<int> AddonIds { get; set; } = new();
    }
}
