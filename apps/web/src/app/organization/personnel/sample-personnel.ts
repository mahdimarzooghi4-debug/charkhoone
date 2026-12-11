export type PersonnelStatus = "فعال" | "در حال تکمیل" | "بدون طرح" | "بررسی بانک" | "دعوت‌شده" | "نیازمند بررسی";
type PersonnelRow = {name:string;nationalCode:string;employeeCode:string;unit:string;source:"API"|"دستی";plan:string;status:PersonnelStatus};

export const samplePersonnel:PersonnelRow[]=[
  {name:"علی رضایی",nationalCode:"***۱۲۳۴",employeeCode:"۱۲۳۴",unit:"فناوری",source:"API",plan:"طرح کارکنان سازمانی",status:"فعال"},
  {name:"مریم احمدی",nationalCode:"***۴۸۱۲",employeeCode:"۱۲۸۱",unit:"مالی",source:"API",plan:"طرح کارکنان سازمانی",status:"در حال تکمیل"},
  {name:"رضا کاظمی",nationalCode:"***۹۰۲۱",employeeCode:"۱۳۰۲",unit:"عملیات",source:"دستی",plan:"—",status:"بدون طرح"},
  {name:"سارا محمدی",nationalCode:"***۳۷۷۰",employeeCode:"۱۳۲۷",unit:"منابع انسانی",source:"API",plan:"طرح مسکن کارکنان",status:"بررسی بانک"},
  {name:"امیر حسینی",nationalCode:"***۷۱۴۳",employeeCode:"۱۳۴۱",unit:"فروش",source:"API",plan:"طرح کارکنان سازمانی",status:"دعوت‌شده"},
  {name:"نگار کریمی",nationalCode:"***۵۵۲۹",employeeCode:"۱۳۶۸",unit:"حقوقی",source:"دستی",plan:"طرح مسکن کارکنان",status:"فعال"},
  {name:"محمد مرادی",nationalCode:"***۸۲۱۰",employeeCode:"۱۳۹۰",unit:"پشتیبانی",source:"API",plan:"—",status:"نیازمند بررسی"},
  {name:"زهرا اکبری",nationalCode:"***۴۴۱۶",employeeCode:"۱۴۰۴",unit:"بازاریابی",source:"API",plan:"طرح کارکنان سازمانی",status:"در حال تکمیل"},
  {name:"حسین عباسی",nationalCode:"***۲۱۹۸",employeeCode:"۱۴۲۲",unit:"تدارکات",source:"دستی",plan:"طرح مسکن کارکنان",status:"فعال"},
  {name:"الهام یوسفی",nationalCode:"***۶۰۳۱",employeeCode:"۱۴۴۰",unit:"فناوری",source:"API",plan:"طرح کارکنان سازمانی",status:"بررسی بانک"},
];

export function personnelRouteId(value: string) {
  let decoded: string;
  try { decoded = decodeURIComponent(value); } catch { return ""; }
  return decoded.replace(/[۰-۹٠-٩]/gu, char => String(char.charCodeAt(0) - (char < "۰" ? 1632 : 1776)));
}
